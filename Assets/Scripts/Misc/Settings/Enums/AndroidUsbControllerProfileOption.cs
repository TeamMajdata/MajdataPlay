#nullable enable
namespace MajdataPlay.Settings
{
    /// <summary>The USB controller type the Android USB controller feature uses.</summary>
    public enum AndroidUsbControllerProfileOption
    {
        /// <summary>Recognizes every supported controller type from its USB descriptors.</summary>
        Auto,

        /// <summary>Uses only General controllers: serial touch, SEGA IO4 buttons and the Mai2LED lighting board.</summary>
        General,

        /// <summary>Uses only Dao controllers, whose single HID report carries every button and sensor.</summary>
        Dao
    }
}
