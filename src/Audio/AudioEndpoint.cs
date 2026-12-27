namespace AudioSwitch.Audio
{
    /// <summary>Immutable snapshot of one active audio endpoint.</summary>
    public sealed class AudioEndpoint
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public AudioDataFlow Flow { get; set; }

        public EndpointFormFactor FormFactor { get; set; }

        public bool IsDefaultConsole { get; set; }

        public bool IsDefaultMultimedia { get; set; }

        public bool IsDefaultCommunications { get; set; }

        /// <summary>True when this endpoint is the current system default for its data flow.</summary>
        public bool IsDefault
        {
            get { return IsDefaultConsole; }
        }

        /// <summary>True only when every role controlled by a switch already uses this endpoint.</summary>
        public bool IsFullyDefault
        {
            get { return IsDefaultConsole && IsDefaultMultimedia && IsDefaultCommunications; }
        }

        /// <summary>True when Windows currently assigns different endpoints to the three roles.</summary>
        public bool HasMixedDefaultRoles
        {
            get { return !(IsDefaultConsole == IsDefaultMultimedia && IsDefaultMultimedia == IsDefaultCommunications); }
        }

        /// <summary>Checks only the roles that the selected switch scope will write.</summary>
        public bool IsDefaultFor(AudioRoleSelection selection)
        {
            if ((selection & AudioRoleSelection.Console) != 0 && !IsDefaultConsole)
            {
                return false;
            }

            if ((selection & AudioRoleSelection.Multimedia) != 0 && !IsDefaultMultimedia)
            {
                return false;
            }

            if ((selection & AudioRoleSelection.Communications) != 0 && !IsDefaultCommunications)
            {
                return false;
            }

            return selection != 0;
        }

        public string TypeLabel
        {
            get { return EndpointFormFactorNames.GetDisplayName(FormFactor, Flow); }
        }

        public override string ToString()
        {
            return Name ?? string.Empty;
        }
    }
}
