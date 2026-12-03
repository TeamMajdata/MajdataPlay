#nullable enable
using System;
using System.Collections.Generic;

namespace MajdataPlay.IO
{
    /// <summary>
    /// A supported Android USB controller family: its stable identifier, the candidate rules Java uses to pre-filter
    /// attached devices, and the deterministic matching of a descriptor snapshot to a bound driver. Matching is a pure
    /// function of the descriptor and never opens a handle. Vendors register a profile through
    /// <see cref="AndroidUsbProfileAttribute"/> without editing a central list.
    /// </summary>
    internal interface IAndroidUsbControllerProfile
    {
        /// <summary>Gets the stable, lower-case profile identifier that the open plan and the logs name.</summary>
        string Id { get; }

        /// <summary>Gets the rules that make a device worth inspecting before its descriptors are read with permission.</summary>
        IReadOnlyList<AndroidUsbCandidateRule> CandidateRules { get; }

        /// <summary>Matches one device descriptor.</summary>
        /// <param name="device">The device, possibly without strings before the permission.</param>
        /// <param name="inputMode">
        /// The button source the user chose; a profile whose controller has a single fixed input report ignores it, and
        /// a profile whose driver depends on it must reflect it in the open plan, so a changed mode changes the plan.
        /// </param>
        /// <returns>The match result; never null.</returns>
        AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode);
    }

    /// <summary>The button source of a controller that offers several, as chosen by the user.</summary>
    internal enum AndroidUsbInputMode
    {
        /// <summary>The controller's IO board input report; its keyboard, if any, stays an ordinary keyboard.</summary>
        Io4 = 0,
        /// <summary>The controller keyboard with the first-player key map.</summary>
        Key1 = 1,
        /// <summary>The controller keyboard with the second-player key map.</summary>
        Key2 = 2,
    }

    /// <summary>
    /// Creates one profile. A factory is named by an assembly-level <see cref="AndroidUsbProfileAttribute"/> and needs
    /// a public parameterless constructor that IL2CPP stripping preserves.
    /// </summary>
    internal interface IAndroidUsbControllerProfileFactory
    {
        /// <summary>Creates the profile.</summary>
        /// <returns>The profile.</returns>
        IAndroidUsbControllerProfile Create();
    }

    /// <summary>
    /// One candidate rule: a device is a candidate when every constraint the rule sets holds, and a profile's rules
    /// are alternatives. A vendor/product pair must match exactly; a name prefix matches the normalized product string
    /// or any normalized interface string. A rule for an exact vendor and product ID may also name the HID interfaces
    /// whose report descriptors Java may read by briefly claiming them, for a controller whose kernel HID driver
    /// owns the interface the profile matches on.
    /// </summary>
    internal sealed class AndroidUsbCandidateRule
    {
        /// <summary>The largest USB interface number.</summary>
        internal const int MaxInterfaceId = 255;

        /// <summary>Creates a rule without forced HID report probes.</summary>
        /// <param name="vendorId">The exact USB vendor ID, or -1 for any.</param>
        /// <param name="productId">The exact USB product ID, or -1 for any.</param>
        /// <param name="namePrefixes">Normalized name prefixes, of which one must match; empty for no name constraint.</param>
        /// <exception cref="ArgumentNullException"><paramref name="namePrefixes"/> is null.</exception>
        /// <exception cref="ArgumentException">The rule sets no constraint.</exception>
        internal AndroidUsbCandidateRule(int vendorId, int productId, IEnumerable<string> namePrefixes)
            : this(vendorId, productId, namePrefixes, Array.Empty<int>())
        {
        }

        /// <summary>Creates a rule.</summary>
        /// <param name="vendorId">The exact USB vendor ID, or -1 for any.</param>
        /// <param name="productId">The exact USB product ID, or -1 for any.</param>
        /// <param name="namePrefixes">Normalized name prefixes, of which one must match; empty for no name constraint.</param>
        /// <param name="hidProbeInterfaces">
        /// The HID interfaces whose report descriptors Java may read by briefly claiming them; duplicates are removed.
        /// Only a rule with an exact vendor and product ID may name any.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="namePrefixes"/> or <paramref name="hidProbeInterfaces"/> is null.</exception>
        /// <exception cref="ArgumentException">
        /// The rule sets no constraint, or it names HID probe interfaces without an exact vendor and product ID.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">A HID probe interface is outside 0 to <see cref="MaxInterfaceId"/>.</exception>
        internal AndroidUsbCandidateRule(int vendorId, int productId, IEnumerable<string> namePrefixes,
            IEnumerable<int> hidProbeInterfaces)
        {
            VendorId = vendorId;
            ProductId = productId;
            NamePrefixes = new List<string>(namePrefixes ?? throw new ArgumentNullException(nameof(namePrefixes)));
            if (vendorId < 0 && productId < 0 && NamePrefixes.Count == 0)
            {
                throw new ArgumentException("A candidate rule must constrain the device.");
            }
            var probes = new SortedSet<int>();
            foreach (var id in hidProbeInterfaces ?? throw new ArgumentNullException(nameof(hidProbeInterfaces)))
            {
                if (id < 0 || id > MaxInterfaceId)
                {
                    throw new ArgumentOutOfRangeException(nameof(hidProbeInterfaces), id, "A USB interface number is 0 to 255.");
                }
                probes.Add(id);
            }
            if (probes.Count > 0 && (vendorId < 0 || productId < 0))
            {
                throw new ArgumentException("Only a rule for an exact vendor and product ID may force HID report probes.",
                    nameof(hidProbeInterfaces));
            }
            HidProbeInterfaces = new List<int>(probes);
        }

        /// <summary>Gets the exact USB vendor ID, or -1 for any.</summary>
        internal int VendorId { get; }
        /// <summary>Gets the exact USB product ID, or -1 for any.</summary>
        internal int ProductId { get; }
        /// <summary>Gets the normalized name prefixes, of which one must match; empty for no name constraint.</summary>
        internal IReadOnlyList<string> NamePrefixes { get; }
        /// <summary>
        /// Gets the HID interfaces, in ascending order, whose report descriptors Java may read by briefly claiming
        /// them; empty for a rule that never claims an interface for a probe.
        /// </summary>
        internal IReadOnlyList<int> HidProbeInterfaces { get; }

        /// <summary>Creates a rule for an exact vendor and product ID.</summary>
        /// <param name="vendorId">The USB vendor ID.</param>
        /// <param name="productId">The USB product ID.</param>
        /// <returns>The rule.</returns>
        internal static AndroidUsbCandidateRule ForDevice(int vendorId, int productId)
        {
            return new AndroidUsbCandidateRule(vendorId, productId, Array.Empty<string>());
        }

        /// <summary>
        /// Creates a rule for an exact vendor and product ID whose listed HID interfaces Java may claim briefly to read
        /// their report descriptors, because the kernel's HID driver owns them. Java reads only these report
        /// descriptors of the device, and only these decide whether its descriptor snapshot is complete.
        /// </summary>
        /// <param name="vendorId">The USB vendor ID.</param>
        /// <param name="productId">The USB product ID.</param>
        /// <param name="hidProbeInterfaces">The HID interface numbers, 0 to <see cref="MaxInterfaceId"/>.</param>
        /// <returns>The rule.</returns>
        /// <exception cref="ArgumentException">The vendor or product ID is not exact.</exception>
        /// <exception cref="ArgumentOutOfRangeException">An interface number is outside 0 to <see cref="MaxInterfaceId"/>.</exception>
        internal static AndroidUsbCandidateRule ForDeviceWithHidProbe(int vendorId, int productId,
            params int[] hidProbeInterfaces)
        {
            return new AndroidUsbCandidateRule(vendorId, productId, Array.Empty<string>(), hidProbeInterfaces);
        }

        /// <summary>Creates a rule for normalized product or interface name prefixes.</summary>
        /// <param name="prefixes">The prefixes, lowercased; they are compared with trimmed, lowercased names.</param>
        /// <returns>The rule.</returns>
        internal static AndroidUsbCandidateRule ForNames(params string[] prefixes)
        {
            return new AndroidUsbCandidateRule(-1, -1, prefixes);
        }

        /// <summary>Returns whether a device satisfies the rule.</summary>
        /// <param name="device">The device.</param>
        /// <returns>True when every constraint holds.</returns>
        internal bool Matches(AndroidUsbDeviceDescriptor device)
        {
            if (VendorId >= 0 && device.VendorId != VendorId)
            {
                return false;
            }
            if (ProductId >= 0 && device.ProductId != ProductId)
            {
                return false;
            }
            if (NamePrefixes.Count == 0)
            {
                return true;
            }
            if (HasPrefix(device.Product))
            {
                return true;
            }
            foreach (var candidate in device.Interfaces)
            {
                if (HasPrefix(candidate.Name))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Returns whether a string starts with one of the name prefixes after normalization.</summary>
        /// <param name="value">The string, or null.</param>
        /// <returns>True when a prefix matches.</returns>
        private bool HasPrefix(string? value)
        {
            if (value is null)
            {
                return false;
            }
            var name = AndroidUsbInterfaceDescriptor.Normalize(value);
            foreach (var prefix in NamePrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>The kinds of match results, ordered so that a more specific result ranks higher.</summary>
    internal enum AndroidUsbMatchKind
    {
        /// <summary>The device is not this profile's controller.</summary>
        Unsupported = 0,
        /// <summary>The device may be this profile's controller; its strings or report descriptors need the permission.</summary>
        AwaitingPermission = 1,
        /// <summary>The device is this profile's controller, but its interfaces cannot be assigned unambiguously.</summary>
        Ambiguous = 2,
        /// <summary>The device is this profile's controller and the binding assigns its interfaces.</summary>
        Match = 3,
    }

    /// <summary>The result of matching one device descriptor against a profile.</summary>
    internal sealed class AndroidUsbProfileMatch
    {
        /// <summary>Gets the shared unsupported result.</summary>
        internal static AndroidUsbProfileMatch Unsupported { get; } = new(AndroidUsbMatchKind.Unsupported, null);
        /// <summary>Gets the shared awaiting-permission result.</summary>
        internal static AndroidUsbProfileMatch AwaitingPermission { get; } = new(AndroidUsbMatchKind.AwaitingPermission, null);
        /// <summary>Gets the shared ambiguous result.</summary>
        internal static AndroidUsbProfileMatch Ambiguous { get; } = new(AndroidUsbMatchKind.Ambiguous, null);

        /// <summary>Creates a result.</summary>
        /// <param name="kind">The result kind.</param>
        /// <param name="binding">The binding of a match, otherwise null.</param>
        private AndroidUsbProfileMatch(AndroidUsbMatchKind kind, AndroidUsbControllerBinding? binding)
        {
            Kind = kind;
            Binding = binding;
        }

        /// <summary>Gets the result kind.</summary>
        internal AndroidUsbMatchKind Kind { get; }
        /// <summary>Gets the binding of a <see cref="AndroidUsbMatchKind.Match"/>, otherwise null.</summary>
        internal AndroidUsbControllerBinding? Binding { get; }

        /// <summary>Creates a match result.</summary>
        /// <param name="binding">The verified binding.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="binding"/> is null.</exception>
        internal static AndroidUsbProfileMatch Of(AndroidUsbControllerBinding binding)
        {
            return new AndroidUsbProfileMatch(AndroidUsbMatchKind.Match, binding ?? throw new ArgumentNullException(nameof(binding)));
        }
    }

    /// <summary>
    /// A verified match of one attached device to one profile. It never opens a handle: it describes the open plan
    /// Java executes and creates the driver that decodes the channels of that plan.
    /// </summary>
    internal abstract class AndroidUsbControllerBinding
    {
        /// <summary>Creates a binding.</summary>
        /// <param name="profileId">The profile identifier.</param>
        /// <param name="device">The bound device.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        protected AndroidUsbControllerBinding(string profileId, AndroidUsbDeviceDescriptor device)
        {
            ProfileId = profileId ?? throw new ArgumentNullException(nameof(profileId));
            Device = device ?? throw new ArgumentNullException(nameof(device));
        }

        /// <summary>Gets the profile identifier.</summary>
        internal string ProfileId { get; }
        /// <summary>Gets the bound device.</summary>
        internal AndroidUsbDeviceDescriptor Device { get; }

        /// <summary>Creates the plan Java executes to open the controller.</summary>
        /// <returns>The plan.</returns>
        internal abstract AndroidUsbOpenPlan CreateOpenPlan();

        /// <summary>Creates a driver for one opened binding generation.</summary>
        /// <returns>The driver, released and awaiting its first reports.</returns>
        internal abstract IAndroidUsbDriver CreateDriver();
    }
}
