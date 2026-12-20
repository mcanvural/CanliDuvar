# Canlı Duvar

[Türkçe](README.tr.md)

A small live wallpaper app for Windows 11. It plays videos, web pages and shaders behind your desktop icons, and stops
by itself when you are in a full-screen game or when a window covers the desktop.

> **Beta.** So far it has been tested on one PC (Windows 11, single 1080p monitor). The interface is in Turkish only.

| | | | |
|---|---|---|---|
| ![Aurora](Wallpapers/.previews/aurora.jpg) | ![Synthwave](Wallpapers/.previews/synthwave.jpg) | ![Nebula](Wallpapers/.previews/nebula.jpg) | ![Lava lamp](Wallpapers/.previews/lavlambasi.jpg) |
| ![Fireflies](Wallpapers/.previews/atesbocekleri.jpg) | ![Fluid colors](Wallpapers/.previews/akiskan.jpg) | ![Minimal clock](Wallpapers/.previews/saat.jpg) | ![Music wave](Wallpapers/.previews/muzik.jpg) |

## Features

- **Wallpapers:** `mp4`, `webm`, `mov` and `m4v` videos, `.html` pages, and Shadertoy-style `.glsl` / `.frag` shaders.
  Eight wallpapers are included.
- **Adding your own:** drag a file onto the window.
- **Automatic pause:** full-screen game, desktop covered by a window, battery power, lock screen, display off, or idle PC.
- **Rotation and day/night:** change wallpapers on a timer, or use one for day and one for night.
- **Music-reactive wallpapers:** they follow whatever is playing on the PC.
- **Lighter videos:** a video larger than your screen (4K on a 1080p monitor) gets a screen-sized copy, made once in the
  background with the Windows video converter. The original file is not changed. This can be turned off.
- **Appearance:** dimming, animation speed, FPS limit and render quality.
- **Control:** tray menu, optional start with Windows, optional <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>P</kbd> shortcut.

## Requirements

- Windows 11, 64-bit
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (normally already part of Windows 11)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), only to build from source

## Download

1. Download `CanliDuvar-<version>-win-x64.zip` from [Releases](https://github.com/mcanvural/CanliDuvar/releases).
2. Extract it to a folder you want to keep, for example inside Documents.
3. Run `app\CanliDuvar.exe`. The zip includes .NET, so there is nothing else to install.

The app is not code-signed, so Windows SmartScreen may show a warning the first time you open it.

## Build and run

```powershell
git clone https://github.com/mcanvural/CanliDuvar.git
cd CanliDuvar
dotnet publish src\CanliDuvar -c Release -o app
.\app\CanliDuvar.exe
```

To make a portable zip that does not need .NET installed, run `tools\paket.ps1`. The zip is written to `dist\`.

On first launch the app adds Start menu and desktop shortcuts and an entry under **Settings > Apps**, all for the
current user. It does not ask for administrator rights.

## Making a wallpaper

Put a folder in `Wallpapers\` with an `index.html` and, optionally, a `wallpaper.json`:

```json
{ "title": "My wallpaper", "file": "index.html" }
```

Animations that use `requestAnimationFrame` follow the FPS limit and the automatic pause without extra code.
To react to music, register a callback. It receives 128 values between 0 and 1, from low to high frequencies:

```js
window.__cd.onAudio(function (bands) { /* draw */ });
```

## How it works

The app places its own window between the desktop icons and the static wallpaper, and renders into it with WebView2.
It uses no kernel driver, installs no keyboard or mouse hooks, and injects nothing into other programs. To decide when to
pause, it reads the position and title of open windows. When the desktop stays covered, the web view is suspended.
A suspended video also gives up its decoder and most of its graphics memory.

This is a description of the design, not a guarantee about any particular anti-cheat system.

## Privacy

- The app has no telemetry or accounts and makes no network requests of its own. WebView2 is a Microsoft component with
  its own behavior, and a web wallpaper you add can load whatever its author wrote. Only add ones you trust.
- System audio is read only while a music-reactive wallpaper is playing. It is not recorded, and the microphone is not used.
- `logs\canliduvar.log` stays on your PC, but it contains the titles of windows that caused a pause.
  Check it before attaching it to a bug report.

## Project layout

| Path | Contents |
|---|---|
| `src\CanliDuvar` | The app (C#, WinForms, WebView2) and its interface in `web\ui` |
| `Wallpapers` | Included wallpapers. Anything you add here is ignored by git |
| `tools` | Portable package script, GPU/CPU measurement script, icon generator, and the tool that rendered the lava lamp video |

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
