using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Login
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="LoginManager"/>.</summary>
    internal sealed class LoginInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal LoginInputActions()
        {
            UsernameFocus = Bind(SensorArea.B2, SensorArea.C, SensorArea.E3);
            PasswordFocus = Bind(SensorArea.B3, SensorArea.B4, SensorArea.E4);
            UsernameClear = Bind(SensorArea.D3);
            PasswordClear = Bind(SensorArea.A3);
            RefreshQr = Bind(SensorArea.A6, SensorArea.B6, SensorArea.E7);
            Cancel = Bind(ButtonZone.A5, SensorArea.A5);
            Submit = Bind(ButtonZone.A4, SensorArea.A4);
        }

        /// <summary>The username field focus sensors.</summary>
        internal UiActionBinding UsernameFocus { get; }

        /// <summary>The password field focus sensors.</summary>
        internal UiActionBinding PasswordFocus { get; }

        /// <summary>The username clear sensor.</summary>
        internal UiActionBinding UsernameClear { get; }

        /// <summary>The password clear sensor.</summary>
        internal UiActionBinding PasswordClear { get; }

        /// <summary>The QR-code refresh sensors.</summary>
        internal UiActionBinding RefreshQr { get; }

        /// <summary>The delayed cancel action over the physical and touch A5 controls.</summary>
        internal UiActionBinding Cancel { get; }

        /// <summary>The delayed submit action over the physical and touch A4 controls.</summary>
        internal UiActionBinding Submit { get; }
    }
}
