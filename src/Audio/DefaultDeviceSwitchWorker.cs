using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AudioSwitch.Audio.Interop;
using AudioSwitch.Platform;

namespace AudioSwitch.Audio
{
    /// <summary>Minimal Core Audio operations used by a switch transaction; replaceable in tests.</summary>
    internal interface IDefaultDeviceSwitchBackend : IDisposable
    {
        string GetDefaultEndpointId(AudioDataFlow flow, AudioRole role);

        int SetDefaultEndpoint(string deviceId, AudioRole role);

        void WaitBeforeReadback(int milliseconds);
    }

    /// <summary>
    /// Owns the Core Audio policy interfaces used for default-device changes on one
    /// dedicated MTA thread. A slow vendor driver can therefore block only this worker;
    /// the WPF dispatcher and its separately-owned enumeration interfaces stay responsive.
    /// </summary>
    internal sealed class DefaultDeviceSwitchWorker : IDisposable
    {
        private const int ReadbackSettleMilliseconds = 100;

        private static readonly AudioRole[] SupportedRoles =
        {
            AudioRole.Console,
            AudioRole.Multimedia,
            AudioRole.Communications
        };

        private sealed class WorkItem
        {
            public string DeviceId;
            public string DeviceName;
            public AudioDataFlow Flow;
            public AudioRoleSelection Roles;
            public TaskCompletionSource<DeviceSwitchResult> Completion;
        }

        private readonly ILogger _logger;
        private readonly Func<IDefaultDeviceSwitchBackend> _backendFactory;
        private readonly BlockingCollection<WorkItem> _queue = new BlockingCollection<WorkItem>();
        private readonly Thread _thread;
        private volatile Exception _initializationException;
        private int _disposed;

        public DefaultDeviceSwitchWorker(ILogger logger)
            : this(logger, delegate { return new CoreAudioBackend(); })
        {
        }

        internal DefaultDeviceSwitchWorker(ILogger logger, Func<IDefaultDeviceSwitchBackend> backendFactory)
        {
            if (logger == null)
            {
                throw new ArgumentNullException("logger");
            }
            if (backendFactory == null)
            {
                throw new ArgumentNullException("backendFactory");
            }

            _logger = logger;
            _backendFactory = backendFactory;
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "AudioSwitch default-device worker"
            };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public Task<DeviceSwitchResult> SwitchAsync(string deviceId, string deviceName, AudioDataFlow flow,
            AudioRoleSelection roles)
        {
            TaskCompletionSource<DeviceSwitchResult> completion =
                new TaskCompletionSource<DeviceSwitchResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (string.IsNullOrEmpty(deviceId))
            {
                completion.SetException(new ArgumentException("设备 ID 无效。", "deviceId"));
                return completion.Task;
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                completion.SetException(new ObjectDisposedException("DefaultDeviceSwitchWorker"));
                return completion.Task;
            }

            Exception initError = _initializationException;
            if (initError != null)
            {
                completion.SetException(initError);
                return completion.Task;
            }

            WorkItem item = new WorkItem
            {
                DeviceId = deviceId,
                DeviceName = deviceName ?? string.Empty,
                Flow = flow,
                Roles = roles,
                Completion = completion
            };

            try
            {
                if (!_queue.TryAdd(item))
                {
                    completion.SetException(new ObjectDisposedException("DefaultDeviceSwitchWorker"));
                }
            }
            catch (ObjectDisposedException)
            {
                completion.TrySetException(new ObjectDisposedException("DefaultDeviceSwitchWorker"));
            }
            catch (InvalidOperationException)
            {
                // Initialization failed and completed the queue; Run() reports the stored error.
                completion.TrySetException(_initializationException
                    ?? new InvalidOperationException("设备切换工作线程不可用。"));
            }

            return completion.Task;
        }

        private void Run()
        {
            IDefaultDeviceSwitchBackend backend = null;

            try
            {
                // Construction happens on the worker thread, so every COM interface is
                // created, called and released by the same MTA apartment.
                backend = _backendFactory();
            }
            catch (Exception ex)
            {
                _initializationException = new InvalidOperationException(
                    "无法初始化后台音频切换接口。请确认 Windows 音频服务正在运行。", ex);
                _queue.CompleteAdding();
                FailPending(_initializationException);
                return;
            }

            try
            {
                foreach (WorkItem item in _queue.GetConsumingEnumerable())
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        item.Completion.TrySetCanceled();
                        continue;
                    }

                    try
                    {
                        DeviceSwitchResult result = Execute(item, backend);
                        item.Completion.TrySetResult(result);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error("后台默认设备切换任务异常终止。", ex);
                        item.Completion.TrySetException(ex);
                    }
                }
            }
            finally
            {
                if (backend != null)
                {
                    try
                    {
                        backend.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _logger.Error("释放后台音频切换接口失败。", ex);
                    }
                }
            }
        }

        private void FailPending(Exception error)
        {
            foreach (WorkItem pending in _queue.GetConsumingEnumerable())
            {
                pending.Completion.TrySetException(error);
            }
        }

        private DeviceSwitchResult Execute(WorkItem item, IDefaultDeviceSwitchBackend backend)
        {
            string switchId = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Stopwatch total = Stopwatch.StartNew();

            // This record is intentionally written before the first COM call. If a driver
            // stalls the worker, the log still identifies the target and the phase reached.
            _logger.Info("switch.begin switch=" + switchId
                + " flow=" + item.Flow
                + " scope=" + item.Roles
                + " targetId=" + Quote(item.DeviceId)
                + " targetName=" + Quote(item.DeviceName));

            List<AudioRole> selectedRoles = new List<AudioRole>();
            foreach (AudioRole role in SupportedRoles)
            {
                if ((item.Roles & ToSelectionFlag(role)) != 0)
                {
                    selectedRoles.Add(role);
                }
            }

            int roleCount = selectedRoles.Count;
            string[] beforeIds = new string[roleCount];
            string[] afterIds = new string[roleCount];
            bool[] writeAttempted = new bool[roleCount];
            int[] hresults = new int[roleCount];
            double[] elapsedMs = new double[roleCount];

            for (int i = 0; i < roleCount; i++)
            {
                beforeIds[i] = backend.GetDefaultEndpointId(item.Flow, selectedRoles[i]);
            }

            StringBuilder baseline = new StringBuilder("switch.baseline switch=").Append(switchId);
            for (int i = 0; i < roleCount; i++)
            {
                baseline.Append(' ').Append(RoleLogName(selectedRoles[i])).Append('=').Append(Quote(beforeIds[i]));
            }
            _logger.Info(baseline.ToString());

            for (int i = 0; i < roleCount; i++)
            {
                AudioRole role = selectedRoles[i];
                string roleName = RoleLogName(role);

                // Roles already pointing at the target are left untouched. This is common
                // when applications changed only communications, and avoids two extra writes.
                if (string.Equals(beforeIds[i], item.DeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    writeAttempted[i] = false;
                    hresults[i] = 0;
                    elapsedMs[i] = 0;
                    _logger.Info("switch.role switch=" + switchId + " role=" + roleName
                        + " action=skipped reason=already-default");
                    continue;
                }

                writeAttempted[i] = true;
                _logger.Info("switch.role.attempt switch=" + switchId + " role=" + roleName);
                Stopwatch roleWatch = Stopwatch.StartNew();
                try
                {
                    hresults[i] = backend.SetDefaultEndpoint(item.DeviceId, role);
                }
                catch (Exception ex)
                {
                    hresults[i] = Marshal.GetHRForException(ex);
                    if (hresults[i] == 0)
                    {
                        hresults[i] = unchecked((int)0x80004005); // E_FAIL fallback
                    }

                    _logger.Error("默认设备切换调用抛出异常 switch=" + switchId + " role=" + roleName, ex);
                }
                finally
                {
                    roleWatch.Stop();
                    elapsedMs[i] = roleWatch.Elapsed.TotalMilliseconds;
                }

                _logger.Info("switch.role.result switch=" + switchId + " role=" + roleName
                    + " hr=" + FormatHResult(hresults[i])
                    + " elapsedMs=" + FormatMilliseconds(elapsedMs[i])
                    + " outcome=" + (hresults[i] >= 0 ? "S_OK" : "FAILED"));
            }

            bool anyWrite = false;
            for (int i = 0; i < roleCount; i++)
            {
                anyWrite |= writeAttempted[i];
            }

            if (anyWrite)
            {
                // Give the audio service a moment to publish defaults before the one and
                // only verification read. We deliberately do not poll in a tight retry loop.
                _logger.Info("switch.settle switch=" + switchId + " delayMs=" + ReadbackSettleMilliseconds);
                backend.WaitBeforeReadback(ReadbackSettleMilliseconds);
            }

            bool[] verified = new bool[roleCount];
            for (int i = 0; i < roleCount; i++)
            {
                afterIds[i] = backend.GetDefaultEndpointId(item.Flow, selectedRoles[i]);
                verified[i] = string.Equals(afterIds[i], item.DeviceId, StringComparison.OrdinalIgnoreCase);
                _logger.Info("switch.readback switch=" + switchId + " role=" + RoleLogName(selectedRoles[i])
                    + " actualId=" + Quote(afterIds[i]) + " match=" + (verified[i] ? "true" : "false"));
            }

            RoleSwitchResult[] roleResults = new RoleSwitchResult[roleCount];
            for (int i = 0; i < roleCount; i++)
            {
                roleResults[i] = new RoleSwitchResult(selectedRoles[i], beforeIds[i], writeAttempted[i],
                    hresults[i], elapsedMs[i], afterIds[i], verified[i]);
            }

            total.Stop();
            DeviceSwitchResult result = new DeviceSwitchResult(switchId, item.DeviceId, item.DeviceName,
                item.Flow, roleResults, total.Elapsed.TotalMilliseconds);

            _logger.Info("switch.end switch=" + switchId + " status=" + result.Outcome
                + " totalMs=" + FormatMilliseconds(result.TotalElapsedMilliseconds));
            return result;
        }

        /// <summary>Production backend; every member is invoked on the worker MTA thread.</summary>
        private sealed class CoreAudioBackend : IDefaultDeviceSwitchBackend
        {
            private readonly IMMDeviceEnumerator _enumerator;
            private readonly IPolicyConfig _policyConfig;

            public CoreAudioBackend()
            {
                _enumerator = CoreAudioNative.CreateComObject<IMMDeviceEnumerator>(
                    AudioIids.CLSID_MMDeviceEnumerator);
                try
                {
                    _policyConfig = CoreAudioNative.CreateComObject<IPolicyConfig>(
                        AudioIids.CLSID_CPolicyConfigClient);
                }
                catch
                {
                    CoreAudioNative.ReleaseComObject(_enumerator);
                    throw;
                }
            }

            public string GetDefaultEndpointId(AudioDataFlow flow, AudioRole role)
            {
                IMMDevice device = null;
                try
                {
                    int hr = _enumerator.GetDefaultAudioEndpoint(ToNativeFlow(flow), ToNativeRole(role), out device);
                    if (hr < 0 || device == null)
                    {
                        return null;
                    }

                    IntPtr buffer;
                    hr = device.GetId(out buffer);
                    if (hr < 0 || buffer == IntPtr.Zero)
                    {
                        return null;
                    }

                    try
                    {
                        return Marshal.PtrToStringUni(buffer);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(buffer);
                    }
                }
                catch
                {
                    return null;
                }
                finally
                {
                    CoreAudioNative.ReleaseComObject(device);
                }
            }

            public int SetDefaultEndpoint(string deviceId, AudioRole role)
            {
                return _policyConfig.SetDefaultEndpoint(deviceId, ToNativeRole(role));
            }

            public void WaitBeforeReadback(int milliseconds)
            {
                Thread.Sleep(milliseconds);
            }

            public void Dispose()
            {
                CoreAudioNative.ReleaseComObject(_policyConfig);
                CoreAudioNative.ReleaseComObject(_enumerator);
            }

            private static EDataFlow ToNativeFlow(AudioDataFlow flow)
            {
                return flow == AudioDataFlow.Playback ? EDataFlow.eRender : EDataFlow.eCapture;
            }

            private static ERole ToNativeRole(AudioRole role)
            {
                switch (role)
                {
                    case AudioRole.Console:
                        return ERole.eConsole;
                    case AudioRole.Multimedia:
                        return ERole.eMultimedia;
                    default:
                        return ERole.eCommunications;
                }
            }
        }

        private static AudioRoleSelection ToSelectionFlag(AudioRole role)
        {
            switch (role)
            {
                case AudioRole.Console:
                    return AudioRoleSelection.Console;
                case AudioRole.Multimedia:
                    return AudioRoleSelection.Multimedia;
                default:
                    return AudioRoleSelection.Communications;
            }
        }

        private static string RoleLogName(AudioRole role)
        {
            switch (role)
            {
                case AudioRole.Console:
                    return "console";
                case AudioRole.Multimedia:
                    return "multimedia";
                default:
                    return "communications";
            }
        }

        private static string FormatHResult(int hresult)
        {
            return "0x" + unchecked((uint)hresult).ToString("X8", CultureInfo.InvariantCulture);
        }

        private static string FormatMilliseconds(double milliseconds)
        {
            return milliseconds.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static string Quote(string value)
        {
            if (value == null)
            {
                return "\"(null)\"";
            }

            StringBuilder builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (char character in value)
            {
                switch (character)
                {
                    case '\\': builder.Append("\\\\"); break;
                    case '"': builder.Append("\\\""); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\t': builder.Append("\\t"); break;
                    default: builder.Append(character); break;
                }
            }
            builder.Append('"');
            return builder.ToString();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _queue.CompleteAdding();
            }
            catch (ObjectDisposedException)
            {
            }

            // A vendor driver call cannot be cancelled. Never make application exit wait
            // indefinitely for such a call; the worker is a background thread.
            bool stopped = _thread.Join(500);
            if (stopped)
            {
                _queue.Dispose();
            }
        }
    }
}
