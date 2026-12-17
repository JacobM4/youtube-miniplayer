# youtube-miniplayer

A Windows tray app that plays YouTube in a small window that stays on top of other windows. Browse YouTube as usual, and when you open a video the window shrinks to just the video. Written in C# with WebView2, for 64-bit Windows 11.

## Features

- Mini view (video only) and normal YouTube browsing
- Always on top
- Click-through
- Transparency
- Four sizes, snap to corner, 16:9 lock
- Open a copied YouTube link
- Runs in the tray
- Optional start with Windows
- Remembers size and position

## Shortcuts

- Ctrl+Alt+P: play / pause
- Ctrl+Alt+Left / Right: back / forward 10s
- Ctrl+Alt+H: show / hide
- Ctrl+Alt+G: click-through

## Install

- Download from [Releases](../../releases/latest): installer or portable zip
- Not signed, so SmartScreen may warn
- Needs the WebView2 runtime (included in Windows 11)
- Installer switches: `/quiet /desktop /startup`, `/uninstall`

## Build

```
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

## License

MIT. The WebView2 libraries are under Microsoft's license.
