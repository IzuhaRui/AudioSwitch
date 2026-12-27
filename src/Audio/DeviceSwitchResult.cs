using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AudioSwitch.Audio
{
    /// <summary>Roles a default-device switch is allowed to write.</summary>
    [Flags]
    public enum AudioRoleSelection
    {
        Console = 1,
        Multimedia = 2,
        Communications = 4,
        WithoutCommunications = Console | Multimedia,
        All = Console | Multimedia | Communications
    }

    /// <summary>Persists the user's role scope without coupling tray UI to the worker.</summary>
    public static class DeviceSwitchRolePolicy
    {
        public const string SettingName = "SwitchRoleScope";

        public static AudioRoleSelection Read(Platform.IAppSettings settings)
        {
            string value = settings == null ? null : settings.GetString(SettingName, "All");
            return string.Equals(value, "WithoutCommunications", StringComparison.OrdinalIgnoreCase)
                ? AudioRoleSelection.WithoutCommunications
                : AudioRoleSelection.All;
        }

        public static string ToSettingValue(AudioRoleSelection selection)
        {
            return selection == AudioRoleSelection.WithoutCommunications
                ? "WithoutCommunications"
                : "All";
        }

        public static bool IsValid(AudioRoleSelection selection)
        {
            return selection == AudioRoleSelection.All
                || selection == AudioRoleSelection.WithoutCommunications;
        }
    }

    /// <summary>The three Windows default-endpoint roles written by AudioSwitch.</summary>
    public enum AudioRole
    {
        Console,
        Multimedia,
        Communications
    }

    public enum DeviceSwitchOutcome
    {
        Failed,
        Partial,
        Succeeded
    }

    /// <summary>Result of one role in a default-device switch transaction.</summary>
    public sealed class RoleSwitchResult
    {
        public RoleSwitchResult(AudioRole role, string defaultBeforeId, bool writeAttempted,
            int hresult, double writeElapsedMilliseconds, string defaultAfterId, bool verified)
        {
            Role = role;
            DefaultBeforeId = defaultBeforeId;
            WriteAttempted = writeAttempted;
            HResult = hresult;
            WriteElapsedMilliseconds = Math.Max(0, writeElapsedMilliseconds);
            DefaultAfterId = defaultAfterId;
            Verified = verified;
        }

        public AudioRole Role { get; private set; }

        public string DefaultBeforeId { get; private set; }

        /// <summary>False when the role already pointed at the target and no write was needed.</summary>
        public bool WriteAttempted { get; private set; }

        public int HResult { get; private set; }

        public double WriteElapsedMilliseconds { get; private set; }

        public string DefaultAfterId { get; private set; }

        public bool Verified { get; private set; }

        public bool WriteSucceeded
        {
            get { return !WriteAttempted || HResult >= 0; }
        }
    }

    /// <summary>Immutable-ish report of a complete multi-role default-device switch.</summary>
    public sealed class DeviceSwitchResult
    {
        public DeviceSwitchResult(string switchId, string targetDeviceId, string targetName,
            AudioDataFlow flow, IEnumerable<RoleSwitchResult> roles, double totalElapsedMilliseconds)
        {
            if (roles == null)
            {
                throw new ArgumentNullException("roles");
            }

            List<RoleSwitchResult> copy = new List<RoleSwitchResult>();
            foreach (RoleSwitchResult role in roles)
            {
                if (role != null)
                {
                    copy.Add(role);
                }
            }

            if (copy.Count == 0)
            {
                throw new ArgumentException("At least one role result is required.", "roles");
            }

            SwitchId = switchId ?? string.Empty;
            TargetDeviceId = targetDeviceId ?? string.Empty;
            TargetName = targetName ?? string.Empty;
            Flow = flow;
            Roles = new ReadOnlyCollection<RoleSwitchResult>(copy);
            TotalElapsedMilliseconds = Math.Max(0, totalElapsedMilliseconds);

            int verified = 0;
            foreach (RoleSwitchResult role in copy)
            {
                if (role.Verified)
                {
                    verified++;
                }
            }

            if (verified == copy.Count)
            {
                Outcome = DeviceSwitchOutcome.Succeeded;
            }
            else if (verified > 0)
            {
                Outcome = DeviceSwitchOutcome.Partial;
            }
            else
            {
                Outcome = DeviceSwitchOutcome.Failed;
            }
        }

        public string SwitchId { get; private set; }

        public string TargetDeviceId { get; private set; }

        public string TargetName { get; private set; }

        public AudioDataFlow Flow { get; private set; }

        public IList<RoleSwitchResult> Roles { get; private set; }

        public double TotalElapsedMilliseconds { get; private set; }

        public DeviceSwitchOutcome Outcome { get; private set; }

        public bool Succeeded
        {
            get { return Outcome == DeviceSwitchOutcome.Succeeded; }
        }

        public RoleSwitchResult FindRole(AudioRole role)
        {
            foreach (RoleSwitchResult result in Roles)
            {
                if (result.Role == role)
                {
                    return result;
                }
            }

            return null;
        }
    }
}
