# Android controller dashboard resources

Android resources of the phone dashboard shown by the Android USB controller feature while the game runs on an external
display. The dashboard logic lives in `Assets/Plugins/Android/src/java/net/majdata/majdataplay/androidcontroller/`;
colors, dimensions, typography, widget templates and drawables are defined here so a theme can be replaced without
touching that logic.

## Artwork provenance

| Resource | Source | Notes |
|---|---|---|
| `src/main/res/drawable-nodpi/android_controller_idle_artwork.png` | `Assets/Sprites/List/xxlb.png` | Unmodified, byte-identical copy (SHA-1 `07a7edffc5d629b7a7aa4a6f2fccd5b7173a1702`). Shown while no game is running. |

The project's existing asset licenses apply to this artwork; keep the original source and its license when
redistributing.

The dashboard uses the Android system typeface (`dashboardFontFamily` / `dashboardBodyFontFamily` in
`src/main/res/values/styles.xml`). The game's `Jua-Regular.ttf` and `AlimamaFangYuanTiVF-Thin-2.ttf` are not copied, so
the APK carries no second copy of those fonts. The former slate/gold settings-card sprites belonged to the removed native
settings panel and are not packaged.

All user-visible dashboard text is delivered by Unity from `Assets/Resources/Langs` (`MAJTEXT_ANDROID_CONTROLLER_*`).
