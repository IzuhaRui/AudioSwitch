using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AudioSwitch.Audio.Interop;
using AudioSwitch.Platform;

namespace AudioSwitch.Audio
{
    /// <summary>
    /// Core Audio endpoint volume and peak metering. All COM objects live on the caller's
    /// thread (the WPF UI thread). Failed endpoints enter an exponential backoff so polling
    /// never turns a transient driver error into a high-frequency retry loop.
    /// </summary>
    public sealed class AudioVolumeService : IAudioVolumeService
    {
        private sealed class MeterEntry
        {
            public IAudioMeterInformation Meter;
            public readonly MeterPollingPolicy Polling = new MeterPollingPolicy();
            public long NextProbeTimestamp;
        }

        private sealed class RetryState
        {
            public int Failures;
            public long RetryAfterTimestamp;
        }

        private readonly ILogger _logger;
        private readonly IMMDeviceEnumerator _enumerator;
        private readonly Dictionary<string, IAudioEndpointVolume> _volumes;
        private readonly Dictionary<string, MeterEntry> _meters;
        private readonly Dictionary<string, RetryState> _volumeRetries;
        private readonly Dictionary<string, RetryState> _meterRetries;
        private readonly ConcurrentDictionary<string, byte> _pendingInvalidations;
        private readonly AudioNotificationClient _notificationClient;
        private bool _notificationsRegistered;
        private bool _disposed;

        public AudioVolumeService(ILogger logger)
        {
            _logger = logger;
            _volumes = new Dictionary<string, IAudioEndpointVolume>(StringComparer.OrdinalIgnoreCase);
            _meters = new Dictionary<string, MeterEntry>(StringComparer.OrdinalIgnoreCase);
            _volumeRetries = new Dictionary<string, RetryState>(StringComparer.OrdinalIgnoreCase);
            _meterRetries = new Dictionary<string, RetryState>(StringComparer.OrdinalIgnoreCase);
            _pendingInvalidations = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            _enumerator = CoreAudioNative.CreateComObject<IMMDeviceEnumerator>(AudioIids.CLSID_MMDeviceEnumerator);
            _notificationClient = new AudioNotificationClient(null, OnDeviceAvailabilityChanged);
            int hr = _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
            _notificationsRegistered = hr >= 0;
            if (hr < 0)
            {
                _logger.Error("注册音量服务设备通知失败: 0x"
                    + unchecked((uint)hr).ToString("X8", CultureInfo.InvariantCulture));
            }
        }

        public event EventHandler<AudioVolumeChangedEventArgs> VolumeChanged;

        public bool TryGetState(string deviceId, out AudioVolumeState state)
        {
            state = null;

            if (_disposed || string.IsNullOrEmpty(deviceId))
            {
                return false;
            }

            ApplyPendingInvalidations();
            long now = Stopwatch.GetTimestamp();
            if (IsBackingOff(_volumeRetries, deviceId, now))
            {
                return false;
            }

            IAudioEndpointVolume volume = GetVolumeInterface(deviceId);
            if (volume == null)
            {
                RecordFailure(_volumeRetries, deviceId, now);
                return false;
            }

            float scalar;
            if (volume.GetMasterVolumeLevelScalar(out scalar) < 0)
            {
                Forget(deviceId);
                RecordFailure(_volumeRetries, deviceId, now);
                return false;
            }

            bool muted;
            if (volume.GetMute(out muted) < 0)
            {
                Forget(deviceId);
                RecordFailure(_volumeRetries, deviceId, now);
                return false;
            }

            ClearBackoff(_volumeRetries, deviceId);
            if (float.IsNaN(scalar) || float.IsInfinity(scalar))
            {
                scalar = 0f;
            }

            state = new AudioVolumeState
            {
                Volume = Math.Max(0f, Math.Min(1f, scalar)),
                Muted = muted
            };
            return true;
        }

        public bool TrySetVolume(string deviceId, float volume)
        {
            if (_disposed || string.IsNullOrEmpty(deviceId))
            {
                return false;
            }

            ApplyPendingInvalidations();
            IAudioEndpointVolume endpointVolume = GetVolumeInterface(deviceId);
            if (endpointVolume == null)
            {
                RecordFailure(_volumeRetries, deviceId, Stopwatch.GetTimestamp());
                return false;
            }

            float clamped = Math.Max(0f, Math.Min(1f, volume));
            Guid eventContext = Guid.Empty;
            int hr = endpointVolume.SetMasterVolumeLevelScalar(clamped, ref eventContext);
            if (hr < 0)
            {
                _logger.Error("设置设备音量失败: 0x" + hr.ToString("X8") + " " + deviceId);
                Forget(deviceId);
                RecordFailure(_volumeRetries, deviceId, Stopwatch.GetTimestamp());
                return false;
            }

            ClearBackoff(_volumeRetries, deviceId);
            AudioVolumeState state;
            if (TryGetState(deviceId, out state))
            {
                RaiseVolumeChanged(deviceId, state, false);
            }

            return true;
        }

        public bool TrySetMute(string deviceId, bool muted)
        {
            if (_disposed || string.IsNullOrEmpty(deviceId))
            {
                return false;
            }

            ApplyPendingInvalidations();
            IAudioEndpointVolume endpointVolume = GetVolumeInterface(deviceId);
            if (endpointVolume == null)
            {
                RecordFailure(_volumeRetries, deviceId, Stopwatch.GetTimestamp());
                return false;
            }

            Guid eventContext = Guid.Empty;
            int hr = endpointVolume.SetMute(muted, ref eventContext);
            if (hr < 0)
            {
                _logger.Error("设置设备静音失败: 0x" + hr.ToString("X8") + " " + deviceId);
                Forget(deviceId);
                RecordFailure(_volumeRetries, deviceId, Stopwatch.GetTimestamp());
                return false;
            }

            ClearBackoff(_volumeRetries, deviceId);
            AudioVolumeState state;
            if (TryGetState(deviceId, out state))
            {
                RaiseVolumeChanged(deviceId, state, true);
            }

            return true;
        }

        private void RaiseVolumeChanged(string deviceId, AudioVolumeState state, bool isMuteChange)
        {
            EventHandler<AudioVolumeChangedEventArgs> handler = VolumeChanged;
            if (handler != null)
            {
                handler(this, new AudioVolumeChangedEventArgs(deviceId, state, isMuteChange));
            }
        }

        public bool TryGetPeakValue(string deviceId, out float peak)
        {
            peak = 0f;

            if (_disposed || string.IsNullOrEmpty(deviceId))
            {
                return false;
            }

            ApplyPendingInvalidations();
            long now = Stopwatch.GetTimestamp();
            if (IsBackingOff(_meterRetries, deviceId, now))
            {
                return false;
            }

            MeterEntry entry;
            if (!_meters.TryGetValue(deviceId, out entry))
            {
                entry = GetMeterInterface(deviceId);
                if (entry == null)
                {
                    RecordFailure(_meterRetries, deviceId, now);
                    return false;
                }
            }

            // Silent endpoints are probed at 2.5 Hz instead of every UI refresh. The UI
            // keeps animating the release from its last sample, so no COM call is needed.
            if (entry.NextProbeTimestamp != 0 && now < entry.NextProbeTimestamp)
            {
                return true;
            }

            float value;
            int hr = entry.Meter.GetPeakValue(out value);
            if (hr < 0)
            {
                ForgetMeter(deviceId);
                RecordFailure(_meterRetries, deviceId, now);
                return false;
            }

            ClearBackoff(_meterRetries, deviceId);
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                value = 0f;
            }

            value = Math.Max(0f, Math.Min(1f, value));
            double intervalSeconds = entry.Polling.RegisterSample(value, now);
            entry.NextProbeTimestamp = AddMilliseconds(now, intervalSeconds * 1000.0);
            peak = value;
            return true;
        }

        private MeterEntry GetMeterInterface(string deviceId)
        {
            IMMDevice device = null;
            try
            {
                int hr = _enumerator.GetDevice(deviceId, out device);
                if (hr < 0 || device == null)
                {
                    LogEndpointFailure("获取设备电平表失败（GetDevice）", deviceId, hr);
                    return null;
                }

                Guid iid = AudioIids.IID_IAudioMeterInformation;
                IntPtr pointer;
                hr = device.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out pointer);
                if (hr < 0 || pointer == IntPtr.Zero)
                {
                    LogEndpointFailure("激活设备电平表失败（Activate）", deviceId, hr);
                    return null;
                }

                try
                {
                    IAudioMeterInformation meter = (IAudioMeterInformation)Marshal.GetObjectForIUnknown(pointer);
                    MeterEntry entry = new MeterEntry { Meter = meter };
                    _meters[deviceId] = entry;
                    return entry;
                }
                finally
                {
                    Marshal.Release(pointer);
                }
            }
            catch (Exception ex)
            {
                _logger.Error("获取设备电平表接口失败: " + deviceId, ex);
                return null;
            }
            finally
            {
                CoreAudioNative.ReleaseComObject(device);
            }
        }

        private void ForgetMeter(string deviceId)
        {
            MeterEntry entry;
            if (_meters.TryGetValue(deviceId, out entry))
            {
                _meters.Remove(deviceId);
                CoreAudioNative.ReleaseComObject(entry.Meter);
            }
        }

        private IAudioEndpointVolume GetVolumeInterface(string deviceId)
        {
            IAudioEndpointVolume cached;
            if (_volumes.TryGetValue(deviceId, out cached))
            {
                return cached;
            }

            IMMDevice device = null;
            try
            {
                int hr = _enumerator.GetDevice(deviceId, out device);
                if (hr < 0 || device == null)
                {
                    LogEndpointFailure("获取设备音量接口失败（GetDevice）", deviceId, hr);
                    return null;
                }

                Guid iid = AudioIids.IID_IAudioEndpointVolume;
                IntPtr pointer;
                hr = device.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out pointer);
                if (hr < 0 || pointer == IntPtr.Zero)
                {
                    LogEndpointFailure("激活设备音量接口失败（Activate）", deviceId, hr);
                    return null;
                }

                try
                {
                    IAudioEndpointVolume volume = (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(pointer);
                    _volumes[deviceId] = volume;
                    return volume;
                }
                finally
                {
                    Marshal.Release(pointer);
                }
            }
            catch (Exception ex)
            {
                _logger.Error("获取设备音量接口失败: " + deviceId, ex);
                return null;
            }
            finally
            {
                CoreAudioNative.ReleaseComObject(device);
            }
        }

        private void Forget(string deviceId)
        {
            IAudioEndpointVolume volume;
            if (_volumes.TryGetValue(deviceId, out volume))
            {
                _volumes.Remove(deviceId);
                CoreAudioNative.ReleaseComObject(volume);
            }
        }

        private void LogEndpointFailure(string operation, string deviceId, int hr)
        {
            _logger.Error(operation + ": " + deviceId + "，HRESULT=0x"
                + unchecked((uint)hr).ToString("X8", CultureInfo.InvariantCulture));
        }

        private static bool IsBackingOff(Dictionary<string, RetryState> states, string deviceId, long now)
        {
            RetryState state;
            return states.TryGetValue(deviceId, out state) && now < state.RetryAfterTimestamp;
        }

        private static void RecordFailure(Dictionary<string, RetryState> states, string deviceId, long now)
        {
            RetryState state;
            if (!states.TryGetValue(deviceId, out state))
            {
                state = new RetryState();
                states[deviceId] = state;
            }

            double delay = EndpointRetryPolicy.DelayMilliseconds(state.Failures);
            state.RetryAfterTimestamp = AddMilliseconds(now, delay);
            if (state.Failures < 5)
            {
                state.Failures++;
            }
        }

        private static void ClearBackoff(Dictionary<string, RetryState> states, string deviceId)
        {
            states.Remove(deviceId);
        }

        private static long AddMilliseconds(long timestamp, double milliseconds)
        {
            return timestamp + (long)(milliseconds * Stopwatch.Frequency / 1000.0);
        }

        private void OnDeviceAvailabilityChanged(string deviceId)
        {
            // IMMNotificationClient callbacks arrive on an audio-service thread. Only
            // queue the id here; the UI-owned COM interfaces are released on its thread
            // by ApplyPendingInvalidations before the next read or write.
            _pendingInvalidations.TryAdd(deviceId, 0);
        }

        private void ApplyPendingInvalidations()
        {
            if (_pendingInvalidations.IsEmpty)
            {
                return;
            }

            foreach (string deviceId in _pendingInvalidations.Keys)
            {
                byte ignored;
                if (!_pendingInvalidations.TryRemove(deviceId, out ignored))
                {
                    continue;
                }

                Forget(deviceId);
                ForgetMeter(deviceId);
                _volumeRetries.Remove(deviceId);
                _meterRetries.Remove(deviceId);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_notificationsRegistered)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                }
                catch
                {
                    // The audio service may already be shutting down.
                }

                _notificationsRegistered = false;
            }

            foreach (IAudioEndpointVolume volume in _volumes.Values)
            {
                CoreAudioNative.ReleaseComObject(volume);
            }

            _volumes.Clear();

            foreach (MeterEntry entry in _meters.Values)
            {
                CoreAudioNative.ReleaseComObject(entry.Meter);
            }

            _meters.Clear();
            _volumeRetries.Clear();
            _meterRetries.Clear();
            _pendingInvalidations.Clear();
            CoreAudioNative.ReleaseComObject(_enumerator);
        }
    }
}
