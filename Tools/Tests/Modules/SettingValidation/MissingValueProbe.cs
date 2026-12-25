using MajdataPlay.Settings;

#nullable enable
/// <summary>Supplies both nullable field and property access to the runtime enumerators.</summary>
internal sealed class MissingValueProbe
{
    /// <summary>Represents an unset boolean choice.</summary>
    [Optional]
    public bool? Toggle = null;

    /// <summary>Gets or sets the read-only display text.</summary>
    public string? Label { get; set; }
}
