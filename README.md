# youtube-miniplayer

Small always-on-top YouTube window for Windows. Open a video and the window shrinks down to just the video. Lives in the tray.

## Download

Get it from [Releases](../../releases/latest):

- `YouTube-Miniplayer-Setup.exe` - installer, no admin needed
- `YouTube-Miniplayer-portable.zip` - unzip and run

The exe isn't signed, so SmartScreen may warn about it. Click More info > Run anyway.

Needs 64-bit Windows 11, or Windows 10 with the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Only tested on Windows 11.

## Usage

Hover over the video to get the toolbar, drag the toolbar to move the window. Click the tray icon to show or hide it. Everything else is in the `...` menu: size, corner, transparency, click-through, start with Windows.

| Shortcut | |
|---|---|
| Ctrl+Alt+P | play / pause |
| Ctrl+Alt+Left / Right | back / forward 10s |
| Ctrl+Alt+H | show / hide |
| Ctrl+Alt+G | click-through on / off |

Shortcuts work from any app and can be turned off in the menu.

You can also pass a link: `"YouTube Miniplayer.exe" https://youtu.be/...`

Settings are in `%LOCALAPPDATA%\YouTubeMiniplayer`.

## Notes

- YouTube's fullscreen button toggles the mini view. There is no real fullscreen.
- Google sometimes blocks sign-in inside embedded browsers.
- The mini view depends on YouTube's page layout, so it can break if they change it.

## Build

```
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

Uses the C# compiler that comes with Windows, no Visual Studio needed. The WebView2 libraries are downloaded from NuGet the first time.

Installer switches: `/quiet /desktop /startup`, and `/uninstall /quiet` to remove.

## License

MIT. The bundled WebView2 libraries are Microsoft's and have their own license.

Not affiliated with YouTube or Google.
