#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace MajdataPlay.IO
{
    /// <summary>One registered profile and its matching priority.</summary>
    internal readonly struct AndroidUsbProfileRegistration
    {
        /// <summary>Creates a registration.</summary>
        /// <param name="priority">The matching priority; lower values are matched first.</param>
        /// <param name="profile">The profile.</param>
        /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
        internal AndroidUsbProfileRegistration(int priority, IAndroidUsbControllerProfile profile)
        {
            Priority = priority;
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        }

        /// <summary>Gets the matching priority; lower values are matched first.</summary>
        internal int Priority { get; }
        /// <summary>Gets the profile.</summary>
        internal IAndroidUsbControllerProfile Profile { get; }
    }

    /// <summary>
    /// The user's controller choices that selection applies: the profile to use, or none to accept every registered
    /// profile, and the button source passed to each profile.
    /// </summary>
    internal readonly struct AndroidUsbControllerPreferences : IEquatable<AndroidUsbControllerPreferences>
    {
        /// <summary>Creates preferences.</summary>
        /// <param name="preferredProfileId">The only profile to match, or null to match every registered profile.</param>
        /// <param name="inputMode">The button source passed to the profiles.</param>
        internal AndroidUsbControllerPreferences(string? preferredProfileId, AndroidUsbInputMode inputMode)
        {
            PreferredProfileId = preferredProfileId;
            InputMode = inputMode;
        }

        /// <summary>Gets the preferences of automatic selection with the IO board input.</summary>
        internal static AndroidUsbControllerPreferences Default => new(null, AndroidUsbInputMode.Io4);

        /// <summary>Gets the only profile to match, or null to match every registered profile.</summary>
        internal string? PreferredProfileId { get; }
        /// <summary>Gets the button source passed to the profiles.</summary>
        internal AndroidUsbInputMode InputMode { get; }

        /// <summary>Returns whether a profile may match under these preferences.</summary>
        /// <param name="profile">The profile.</param>
        /// <returns>True without a preferred profile, or for the preferred profile.</returns>
        internal bool Allows(IAndroidUsbControllerProfile profile)
        {
            return PreferredProfileId is null || string.Equals(profile.Id, PreferredProfileId, StringComparison.Ordinal);
        }

        /// <summary>Returns whether two preferences are equal.</summary>
        /// <param name="other">The other preferences.</param>
        /// <returns>True when the preferred profile and the input mode are equal.</returns>
        public bool Equals(AndroidUsbControllerPreferences other)
        {
            return string.Equals(PreferredProfileId, other.PreferredProfileId, StringComparison.Ordinal)
                && InputMode == other.InputMode;
        }

        /// <summary>Returns whether an object holds equal preferences.</summary>
        /// <param name="obj">The object.</param>
        /// <returns>True for equal preferences.</returns>
        public override bool Equals(object? obj)
        {
            return obj is AndroidUsbControllerPreferences other && Equals(other);
        }

        /// <summary>Returns the hash code.</summary>
        /// <returns>A hash of the preferred profile and the input mode.</returns>
        public override int GetHashCode()
        {
            return ((PreferredProfileId is null ? 0 : StringComparer.Ordinal.GetHashCode(PreferredProfileId)) * 397)
                ^ (int)InputMode;
        }

        /// <summary>Describes the preferences for the logs.</summary>
        /// <returns>The preferred profile, or <c>auto</c>, and the input mode.</returns>
        public override string ToString()
        {
            return (PreferredProfileId ?? "auto") + "/" + InputMode;
        }
    }

    /// <summary>The action C# returns to Java for one descriptor catalogue revision through <c>selectUsb</c>.</summary>
    internal enum AndroidUsbSelectionAction
    {
        /// <summary>Nothing to open or request now.</summary>
        Wait = 0,
        /// <summary>Candidates are attached but no profile supports them.</summary>
        Unsupported = 1,
        /// <summary>A supported controller cannot be assigned unambiguously.</summary>
        Ambiguous = 2,
        /// <summary>Request the USB permission of the selected device.</summary>
        RequestPermission = 3,
        /// <summary>Open the selected device with the attached plan.</summary>
        Open = 4,
    }

    /// <summary>The controller status a selection implies, numbered like Java's <c>ControllerStatus</c>.</summary>
    internal enum AndroidUsbSelectionStatus
    {
        /// <summary>No candidate device is attached.</summary>
        WaitingForController = 0,
        /// <summary>A candidate awaits the USB permission.</summary>
        PermissionRequired = 1,
        /// <summary>Every candidate that needs the permission was denied during its attachment.</summary>
        PermissionDenied = 2,
        /// <summary>Candidates are attached but no profile supports them.</summary>
        UnsupportedDevice = 3,
        /// <summary>A supported controller cannot be assigned unambiguously.</summary>
        AmbiguousDevice = 4,
        /// <summary>A controller is being opened.</summary>
        Connecting = 5,
    }

    /// <summary>The result of selecting a controller among the devices of one catalogue revision.</summary>
    internal sealed class AndroidUsbSelection
    {
        /// <summary>Creates a selection.</summary>
        /// <param name="action">The action.</param>
        /// <param name="status">The implied controller status.</param>
        /// <param name="device">The device to open or ask the permission for, or null.</param>
        /// <param name="binding">The binding to open, or null.</param>
        internal AndroidUsbSelection(AndroidUsbSelectionAction action, AndroidUsbSelectionStatus status,
                                     AndroidUsbDeviceDescriptor? device, AndroidUsbControllerBinding? binding)
        {
            Action = action;
            Status = status;
            Device = device;
            Binding = binding;
        }

        /// <summary>Gets the action.</summary>
        internal AndroidUsbSelectionAction Action { get; }
        /// <summary>Gets the implied controller status.</summary>
        internal AndroidUsbSelectionStatus Status { get; }
        /// <summary>Gets the device to open or ask the permission for, or null.</summary>
        internal AndroidUsbDeviceDescriptor? Device { get; }
        /// <summary>Gets the binding of <see cref="AndroidUsbSelectionAction.Open"/>, otherwise null.</summary>
        internal AndroidUsbControllerBinding? Binding { get; }
    }

    /// <summary>
    /// The registered Android USB controller profiles. The shared registry reads the
    /// <see cref="AndroidUsbProfileAttribute"/> registrations of its assembly once, on first use, so a disabled
    /// controller feature does no work. Profiles are ordered by priority and then by ordinal identifier; a repeated
    /// identifier is rejected. Matching and selection are deterministic and independent of enumeration order.
    /// </summary>
    internal sealed class AndroidUsbProfileRegistry
    {
        /// <summary>The version of the candidate rules JSON.</summary>
        internal const int RulesVersion = 1;

        /// <summary>The registry of every profile registered in this assembly, created on first use.</summary>
        private static readonly Lazy<AndroidUsbProfileRegistry> s_sharedRegistry =
            new(() => FromAssembly(typeof(AndroidUsbProfileRegistry).Assembly));

        /// <summary>The profiles in matching order.</summary>
        private readonly List<IAndroidUsbControllerProfile> _profiles = new();

        /// <summary>Creates a registry.</summary>
        /// <param name="registrations">The registrations, in any order.</param>
        /// <exception cref="ArgumentNullException"><paramref name="registrations"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Two profiles share an identifier, or an identifier is empty.</exception>
        internal AndroidUsbProfileRegistry(IEnumerable<AndroidUsbProfileRegistration> registrations)
        {
            if (registrations is null)
            {
                throw new ArgumentNullException(nameof(registrations));
            }
            var ordered = new List<AndroidUsbProfileRegistration>(registrations);
            ordered.Sort((left, right) =>
            {
                var order = left.Priority.CompareTo(right.Priority);
                return order != 0 ? order : string.CompareOrdinal(left.Profile.Id, right.Profile.Id);
            });
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var registration in ordered)
            {
                var id = registration.Profile.Id;
                if (string.IsNullOrEmpty(id))
                {
                    throw new InvalidOperationException("An Android USB controller profile has no identifier.");
                }
                if (!ids.Add(id))
                {
                    throw new InvalidOperationException($"The Android USB controller profile '{id}' is registered twice.");
                }
                _profiles.Add(registration.Profile);
            }
            CandidateRulesJson = BuildRulesJson(_profiles);
        }

        /// <summary>Gets the registry of every profile registered in this assembly, reading the registrations on first use.</summary>
        /// <exception cref="InvalidOperationException">A registration is invalid.</exception>
        internal static AndroidUsbProfileRegistry Shared => s_sharedRegistry.Value;

        /// <summary>Gets the profiles in matching order.</summary>
        internal IReadOnlyList<IAndroidUsbControllerProfile> Profiles => _profiles;

        /// <summary>
        /// Gets the immutable candidate rules Java installs with <c>setEnabled(true, rules)</c>:
        /// <c>{"version":1,"rules":[{"profile":id,"vendorId":v|-1,"productId":p|-1,"names":[prefix]}]}</c>. A device is
        /// a candidate when it satisfies every constraint of any rule.
        /// </summary>
        internal string CandidateRulesJson { get; }

        /// <summary>Creates a registry from the <see cref="AndroidUsbProfileAttribute"/> registrations of an assembly.</summary>
        /// <param name="assembly">The assembly.</param>
        /// <returns>The registry.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="assembly"/> is null.</exception>
        /// <exception cref="InvalidOperationException">A registration is invalid or repeats a profile identifier.</exception>
        internal static AndroidUsbProfileRegistry FromAssembly(Assembly assembly)
        {
            if (assembly is null)
            {
                throw new ArgumentNullException(nameof(assembly));
            }
            var registrations = new List<AndroidUsbProfileRegistration>();
            foreach (var attribute in assembly.GetCustomAttributes(typeof(AndroidUsbProfileAttribute), false))
            {
                var registration = (AndroidUsbProfileAttribute)attribute;
                registrations.Add(new AndroidUsbProfileRegistration(registration.Priority, CreateProfile(registration.FactoryType)));
            }
            return new AndroidUsbProfileRegistry(registrations);
        }

        /// <summary>Returns the profile with an identifier.</summary>
        /// <param name="id">The profile identifier.</param>
        /// <returns>The profile, or null.</returns>
        internal IAndroidUsbControllerProfile? FindProfile(string id)
        {
            foreach (var profile in _profiles)
            {
                if (string.Equals(profile.Id, id, StringComparison.Ordinal))
                {
                    return profile;
                }
            }
            return null;
        }

        /// <summary>Returns whether any profile's candidate rules accept a device.</summary>
        /// <param name="device">The device, possibly without strings.</param>
        /// <returns>True when the device is worth inspecting; other devices are never opened.</returns>
        internal bool IsCandidate(AndroidUsbDeviceDescriptor device)
        {
            foreach (var profile in _profiles)
            {
                if (IsCandidate(profile, device))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Matches one device against every profile in order: a match wins; otherwise the highest-ranked result, so an
        /// ambiguity outranks a pending permission, which outranks unsupported.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <returns>The combined result under <see cref="AndroidUsbControllerPreferences.Default"/>; never null.</returns>
        internal AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device)
        {
            return Match(device, AndroidUsbControllerPreferences.Default);
        }

        /// <summary>
        /// Matches one device against every profile the preferences allow, in order: a match wins; otherwise the
        /// highest-ranked result, so an ambiguity outranks a pending permission, which outranks unsupported.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="preferences">The preferred profile, which excludes every other profile, and the input mode.</param>
        /// <returns>The combined result; never null.</returns>
        internal AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbControllerPreferences preferences)
        {
            var best = AndroidUsbProfileMatch.Unsupported;
            foreach (var profile in _profiles)
            {
                if (!preferences.Allows(profile) || !IsCandidate(profile, device))
                {
                    continue;
                }
                var result = profile.Match(device, preferences.InputMode);
                if (result.Kind == AndroidUsbMatchKind.Match)
                {
                    return result;
                }
                if (result.Kind > best.Kind)
                {
                    best = result;
                }
            }
            return best;
        }

        /// <summary>
        /// Selects the controller among the devices of one catalogue revision. Devices the user denied during their
        /// attachment are skipped, so they never hide another supported device. The current controller is kept while
        /// it still matches; otherwise the matching device with the ordinally lowest path wins. A permitted selection
        /// opens. Otherwise the permission is requested for the selected device, or else for the first other
        /// candidate that may match, unless a request is already outstanding. Without any of those the result reports
        /// an ambiguity, unsupported candidates, or waiting.
        /// </summary>
        /// <param name="devices">The devices of the revision.</param>
        /// <param name="currentAttachment">The attachment token of the controller in use, or zero.</param>
        /// <param name="pendingPermission">The attachment token of the outstanding permission request, or zero.</param>
        /// <returns>The selection under <see cref="AndroidUsbControllerPreferences.Default"/>; never null.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="devices"/> is null.</exception>
        internal AndroidUsbSelection Select(IReadOnlyList<AndroidUsbDeviceDescriptor> devices, long currentAttachment,
                                            long pendingPermission)
        {
            return Select(devices, currentAttachment, pendingPermission, AndroidUsbControllerPreferences.Default);
        }

        /// <summary>
        /// Selects the controller among the devices of one catalogue revision like
        /// <see cref="Select(IReadOnlyList{AndroidUsbDeviceDescriptor}, long, long)"/>, matching only the profiles the
        /// preferences allow, so a device of another profile is reported as unsupported and is never opened.
        /// </summary>
        /// <param name="devices">The devices of the revision.</param>
        /// <param name="currentAttachment">The attachment token of the controller in use, or zero.</param>
        /// <param name="pendingPermission">The attachment token of the outstanding permission request, or zero.</param>
        /// <param name="preferences">The preferred profile and the input mode.</param>
        /// <returns>The selection; never null.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="devices"/> is null.</exception>
        internal AndroidUsbSelection Select(IReadOnlyList<AndroidUsbDeviceDescriptor> devices, long currentAttachment,
                                            long pendingPermission, AndroidUsbControllerPreferences preferences)
        {
            if (devices is null)
            {
                throw new ArgumentNullException(nameof(devices));
            }
            var matches = new AndroidUsbProfileMatch[devices.Count];
            AndroidUsbDeviceDescriptor? selected = null;
            AndroidUsbControllerBinding? binding = null;
            for (var i = 0; i < devices.Count; i++)
            {
                var device = devices[i];
                matches[i] = IsCandidate(device) ? Match(device, preferences) : AndroidUsbProfileMatch.Unsupported;
                if (device.IsDenied || matches[i].Kind != AndroidUsbMatchKind.Match)
                {
                    continue;
                }
                if (currentAttachment != 0 && device.Attachment == currentAttachment)
                {
                    selected = device;
                    binding = matches[i].Binding;
                    break;
                }
                if (selected is null || string.CompareOrdinal(device.DevicePath, selected.DevicePath) < 0)
                {
                    selected = device;
                    binding = matches[i].Binding;
                }
            }
            if (selected is not null && selected.IsPermitted)
            {
                return new AndroidUsbSelection(AndroidUsbSelectionAction.Open, AndroidUsbSelectionStatus.Connecting,
                    selected, binding);
            }
            var ask = selected;
            var needsPermission = selected is not null;
            for (var i = 0; ask is null && i < devices.Count; i++)
            {
                if (devices[i].IsPermitted || matches[i].Kind == AndroidUsbMatchKind.Unsupported)
                {
                    continue;
                }
                needsPermission = true;
                if (!devices[i].IsDenied)
                {
                    ask = devices[i];
                }
            }
            if (ask is not null)
            {
                // One permission request is outstanding at a time.
                var action = pendingPermission == 0 ? AndroidUsbSelectionAction.RequestPermission : AndroidUsbSelectionAction.Wait;
                return new AndroidUsbSelection(action, AndroidUsbSelectionStatus.PermissionRequired, ask, null);
            }
            if (needsPermission)
            {
                return new AndroidUsbSelection(AndroidUsbSelectionAction.Wait, AndroidUsbSelectionStatus.PermissionDenied,
                    null, null);
            }
            return Unmatched(devices, matches);
        }

        /// <summary>Summarizes why no controller was selected.</summary>
        /// <param name="devices">The devices of the revision.</param>
        /// <param name="matches">The match result of each device.</param>
        /// <returns>An ambiguity first, then unsupported candidates, otherwise waiting.</returns>
        private AndroidUsbSelection Unmatched(IReadOnlyList<AndroidUsbDeviceDescriptor> devices,
                                              AndroidUsbProfileMatch[] matches)
        {
            var status = AndroidUsbSelectionStatus.WaitingForController;
            for (var i = 0; i < devices.Count; i++)
            {
                if (!IsCandidate(devices[i]))
                {
                    continue;
                }
                if (matches[i].Kind == AndroidUsbMatchKind.Ambiguous)
                {
                    return new AndroidUsbSelection(AndroidUsbSelectionAction.Ambiguous,
                        AndroidUsbSelectionStatus.AmbiguousDevice, devices[i], null);
                }
                if (matches[i].Kind == AndroidUsbMatchKind.AwaitingPermission)
                {
                    status = AndroidUsbSelectionStatus.PermissionRequired;
                }
                else if (status == AndroidUsbSelectionStatus.WaitingForController)
                {
                    status = AndroidUsbSelectionStatus.UnsupportedDevice;
                }
            }
            var action = status == AndroidUsbSelectionStatus.UnsupportedDevice
                ? AndroidUsbSelectionAction.Unsupported : AndroidUsbSelectionAction.Wait;
            return new AndroidUsbSelection(action, status, null, null);
        }

        /// <summary>Returns whether one profile's candidate rules accept a device.</summary>
        /// <param name="profile">The profile.</param>
        /// <param name="device">The device.</param>
        /// <returns>True when any rule matches.</returns>
        private static bool IsCandidate(IAndroidUsbControllerProfile profile, AndroidUsbDeviceDescriptor device)
        {
            foreach (var rule in profile.CandidateRules)
            {
                if (rule.Matches(device))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Instantiates the profile of a factory type.</summary>
        /// <param name="factoryType">The factory type.</param>
        /// <returns>The profile.</returns>
        /// <exception cref="InvalidOperationException">The type is no factory or cannot be instantiated.</exception>
        private static IAndroidUsbControllerProfile CreateProfile(Type factoryType)
        {
            if (!typeof(IAndroidUsbControllerProfileFactory).IsAssignableFrom(factoryType))
            {
                throw new InvalidOperationException($"{factoryType.FullName} is not an Android USB controller profile factory.");
            }
            object? instance;
            try
            {
                instance = Activator.CreateInstance(factoryType);
            }
            catch (Exception e) when (e is MissingMethodException || e is MemberAccessException || e is TargetInvocationException)
            {
                throw new InvalidOperationException($"{factoryType.FullName} cannot be instantiated: {e.Message}", e);
            }
            var factory = (IAndroidUsbControllerProfileFactory)instance!;
            return factory.Create() ?? throw new InvalidOperationException($"{factoryType.FullName} created no profile.");
        }

        /// <summary>Serializes the candidate rules of the profiles.</summary>
        /// <param name="profiles">The profiles in matching order.</param>
        /// <returns>The rules JSON.</returns>
        private static string BuildRulesJson(IReadOnlyList<IAndroidUsbControllerProfile> profiles)
        {
            var builder = new StringBuilder(256);
            builder.Append('{');
            AndroidUsbJson.WriteProperty(builder, "version", RulesVersion, true);
            AndroidUsbJson.WriteName(builder, "rules", false);
            builder.Append('[');
            var first = true;
            foreach (var profile in profiles)
            {
                foreach (var rule in profile.CandidateRules)
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }
                    first = false;
                    builder.Append('{');
                    AndroidUsbJson.WriteProperty(builder, "profile", profile.Id, true);
                    AndroidUsbJson.WriteProperty(builder, "vendorId", rule.VendorId);
                    AndroidUsbJson.WriteProperty(builder, "productId", rule.ProductId);
                    AndroidUsbJson.WriteName(builder, "names", false);
                    builder.Append('[');
                    for (var i = 0; i < rule.NamePrefixes.Count; i++)
                    {
                        if (i > 0)
                        {
                            builder.Append(',');
                        }
                        AndroidUsbJson.WriteString(builder, rule.NamePrefixes[i]);
                    }
                    builder.Append(']');
                    // Optional, so the rules of every other profile stay byte-identical for older readers.
                    if (rule.HidProbeInterfaces.Count > 0)
                    {
                        AndroidUsbJson.WriteName(builder, "hidProbeInterfaces", false);
                        builder.Append('[');
                        for (var i = 0; i < rule.HidProbeInterfaces.Count; i++)
                        {
                            if (i > 0)
                            {
                                builder.Append(',');
                            }
                            builder.Append(rule.HidProbeInterfaces[i].ToString(CultureInfo.InvariantCulture));
                        }
                        builder.Append(']');
                    }
                    builder.Append('}');
                }
            }
            builder.Append("]}");
            return builder.ToString();
        }
    }
}
