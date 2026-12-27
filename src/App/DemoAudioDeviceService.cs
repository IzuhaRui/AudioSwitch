using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AudioSwitch.Audio;

namespace AudioSwitch.Host
{
    /// <summary>Demo device list used by the developer preview/screenshot modes.</summary>
    internal sealed class DemoAudioDeviceService : IAudioDeviceService
    {
        private readonly List<AudioEndpoint> _endpoints;

        public DemoAudioDeviceService()
        {
            _endpoints = CreateEndpoints();
        }

        public event EventHandler DevicesChanged;

        public IList<AudioEndpoint> GetEndpoints()
        {
            return new List<AudioEndpoint>(_endpoints);
        }

        public IList<string> GetKnownDeviceIds()
        {
            List<string> ids = new List<string>();
            foreach (AudioEndpoint endpoint in GetEndpoints())
            {
                if (!string.IsNullOrEmpty(endpoint.Id))
                {
                    ids.Add(endpoint.Id);
                }
            }

            return ids;
        }

        public string GetDefaultEndpointId(AudioDataFlow flow)
        {
            foreach (AudioEndpoint endpoint in _endpoints)
            {
                if (endpoint.Flow == flow && endpoint.IsDefault)
                {
                    return endpoint.Id;
                }
            }

            return null;
        }

        public Task<DeviceSwitchResult> SetDefaultDeviceAsync(string deviceId, AudioDataFlow flow,
            string deviceName, AudioRoleSelection roles)
        {
            string beforeConsole = GetDefaultEndpointId(flow);
            foreach (AudioEndpoint endpoint in _endpoints)
            {
                if (endpoint.Flow != flow)
                {
                    continue;
                }

                bool target = string.Equals(endpoint.Id, deviceId, StringComparison.Ordinal);
                if ((roles & AudioRoleSelection.Console) != 0)
                {
                    endpoint.IsDefaultConsole = target;
                }
                if ((roles & AudioRoleSelection.Multimedia) != 0)
                {
                    endpoint.IsDefaultMultimedia = target;
                }
                if ((roles & AudioRoleSelection.Communications) != 0)
                {
                    endpoint.IsDefaultCommunications = target;
                }
            }

            EventHandler handler = DevicesChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }

            List<RoleSwitchResult> roleResults = new List<RoleSwitchResult>();
            if ((roles & AudioRoleSelection.Console) != 0)
            {
                roleResults.Add(new RoleSwitchResult(AudioRole.Console, beforeConsole, true, 0, 0.1, deviceId, true));
            }
            if ((roles & AudioRoleSelection.Multimedia) != 0)
            {
                roleResults.Add(new RoleSwitchResult(AudioRole.Multimedia, beforeConsole, true, 0, 0.1, deviceId, true));
            }
            if ((roles & AudioRoleSelection.Communications) != 0)
            {
                roleResults.Add(new RoleSwitchResult(AudioRole.Communications, beforeConsole, true, 0, 0.1, deviceId, true));
            }
            DeviceSwitchResult result = new DeviceSwitchResult("demo-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                deviceId, deviceName, flow, roleResults, 0.3);
            return Task.FromResult(result);
        }

        public void Dispose()
        {
        }

        private static List<AudioEndpoint> CreateEndpoints()
        {
            List<AudioEndpoint> endpoints = new List<AudioEndpoint>();

            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-playback-1",
                Name = "扬声器 (Realtek High Definition Audio)",
                Flow = AudioDataFlow.Playback,
                FormFactor = EndpointFormFactor.Speakers,
                IsDefaultConsole = true,
                IsDefaultMultimedia = true,
                IsDefaultCommunications = true
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-playback-2",
                Name = "耳机 (QCY MeloBuds N65 Stereo)",
                Flow = AudioDataFlow.Playback,
                FormFactor = EndpointFormFactor.Headphones
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-playback-3",
                Name = "24B1W1 (NVIDIA High Definition Audio)",
                Flow = AudioDataFlow.Playback,
                FormFactor = EndpointFormFactor.DigitalAudioDisplayDevice
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-playback-4",
                Name = "数字音频 (HDMI) (High Definition Audio Device)",
                Flow = AudioDataFlow.Playback,
                FormFactor = EndpointFormFactor.SPDIF
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-recording-1",
                Name = "麦克风阵列 (Realtek High Definition Audio)",
                Flow = AudioDataFlow.Recording,
                FormFactor = EndpointFormFactor.Microphone,
                IsDefaultConsole = true,
                IsDefaultMultimedia = true,
                IsDefaultCommunications = true
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-recording-2",
                Name = "麦克风 (USB Audio Device)",
                Flow = AudioDataFlow.Recording,
                FormFactor = EndpointFormFactor.Microphone
            });
            endpoints.Add(new AudioEndpoint
            {
                Id = "demo-recording-3",
                Name = "立体声混音 (Realtek High Definition Audio)",
                Flow = AudioDataFlow.Recording,
                FormFactor = EndpointFormFactor.LineLevel
            });

            return endpoints;
        }
    }
}
