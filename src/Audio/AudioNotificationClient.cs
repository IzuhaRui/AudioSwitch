using System;
using System.Runtime.InteropServices;
using AudioSwitch.Audio.Interop;

namespace AudioSwitch.Audio
{
    /// <summary>Receives device change notifications from the Windows audio service.</summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class AudioNotificationClient : IMMNotificationClient
    {
        private readonly Action _onChanged;
        private readonly Action<string> _onDeviceAvailabilityChanged;

        public AudioNotificationClient(Action onChanged)
            : this(onChanged, null)
        {
        }

        public AudioNotificationClient(Action onChanged, Action<string> onDeviceAvailabilityChanged)
        {
            if (onChanged == null && onDeviceAvailabilityChanged == null)
            {
                throw new ArgumentNullException("onChanged");
            }

            _onChanged = onChanged;
            _onDeviceAvailabilityChanged = onDeviceAvailabilityChanged;
        }

        public int OnDeviceStateChanged(string deviceId, int newState)
        {
            NotifyAvailability(deviceId);
            Notify();
            return AudioConstants.S_OK;
        }

        public int OnDeviceAdded(string deviceId)
        {
            NotifyAvailability(deviceId);
            Notify();
            return AudioConstants.S_OK;
        }

        public int OnDeviceRemoved(string deviceId)
        {
            NotifyAvailability(deviceId);
            Notify();
            return AudioConstants.S_OK;
        }

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            Notify();
            return AudioConstants.S_OK;
        }

        public int OnPropertyValueChanged(string deviceId, PROPERTYKEY key)
        {
            Notify();
            return AudioConstants.S_OK;
        }

        private void Notify()
        {
            Action onChanged = _onChanged;
            if (onChanged == null)
            {
                return;
            }

            try
            {
                onChanged();
            }
            catch
            {
                // A notification handler must never bubble an exception back into COM.
            }
        }

        private void NotifyAvailability(string deviceId)
        {
            Action<string> handler = _onDeviceAvailabilityChanged;
            if (handler == null || string.IsNullOrEmpty(deviceId))
            {
                return;
            }

            try
            {
                handler(deviceId);
            }
            catch
            {
                // A notification handler must never bubble an exception back into COM.
            }
        }
    }
}
