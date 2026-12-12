# Windows Player startup display checks

Use an isolated Windows Player built with the Unity version in
`ProjectSettings/ProjectVersion.txt`. Set the four options under
`Rendering` in the copy's `system-settings.json`. Restart the Player for each row.
Start in a window, keep it in the foreground and use a display mode the monitor supports.

| FullScreen | ExclusiveFullScreen | Topmost | Expected result after startup |
| --- | --- | --- | --- |
| false | true | false | Windowed, with no topmost flag |
| false | true | true | Windowed, above ordinary windows |
| true | false | false | FullScreenWindow |
| true | false | true | FullScreenWindow, still above ordinary windows after the mode switch |
| true | true | false | ExclusiveFullScreen when the display and driver allow it |

Run the fullscreen rows with an explicit supported resolution and again with
`Resolution` set to `auto`. Record `Screen.fullScreenMode` and the actual render
size after the title screen loads. For the default `1080x1920` on a landscape
display, record any mode substitution separately. Check the Player log for DXGI
fallbacks if an exclusive request loses focus or cannot be honored.

For both topmost rows, inspect `WS_EX_TOPMOST` on the visible Player window
after startup. Place an ordinary window over the Player to confirm the result.
A positive enumeration count or a flag set during the first frame is insufficient.
Unity can reset the flag when the new display mode takes effect.
