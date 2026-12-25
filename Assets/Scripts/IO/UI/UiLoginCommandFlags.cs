using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>The commands that a login input frame can request from the authorization state machine.</summary>
    [Flags]
    internal enum UiLoginCommandFlags
    {
        /// <summary>No command.</summary>
        None = 0,
        /// <summary>Requests a new QR code authorization session.</summary>
        RefreshQrCode = 1,
        /// <summary>Cancels the current authorization attempt and leaves the login scene.</summary>
        Cancel = 2,
        /// <summary>Submits the current credentials.</summary>
        Submit = 4
    }
}
