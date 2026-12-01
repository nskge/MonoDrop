# MONODROP

MONODROP is a native Windows desktop app for reviewing and downloading publicly accessible media supported by [yt-dlp](https://github.com/yt-dlp/yt-dlp). It uses WPF and .NET 10.

The interface is English by default. Portuguese (Brazil) is available in **Settings → Language**.

## Features

- Analyze a media link or playlist before starting a download.
- Review playlist tracks and choose which ones to download.
- Choose audio or video, available format and quality, and an output folder.
- Track progress, cancel or retry jobs, and remove completed files from the queue.
- Save local preferences between sessions.
- Use a session-only activity history.

## Supported content

The app works with public links that the installed yt-dlp extractor can analyze. Availability depends on the source, the individual link, and the installed yt-dlp version. Private, gated, or sign-in-only content is not supported. MONODROP does not read browser profiles or cookie files.

Public Spotify track, album, and playlist links can be analyzed in the app. For each selected track, MONODROP searches YouTube for a matching recording and downloads its audio with yt-dlp. The audio does not come from Spotify, and automatic matching may choose a different version. Spotify's public playlist page may expose only part of a long playlist; the app marks a partial list when detected. Audio conversion uses FFmpeg when required. Selecting a higher bitrate or a lossless output cannot restore quality missing from the source. The **Original GIF** option only works when the source provides a GIF; MONODROP does not convert video to GIF.

Use the app only with content you are authorized to access and save, and follow the rules that apply to you and the source service.

## Requirements

- Windows 10 or later, 64-bit.
- .NET 10 SDK to build from source.
- `yt-dlp.exe` for media analysis and downloads.
- `ffmpeg.exe` and `ffprobe.exe` for audio conversion and video remuxing.

For a source build, place the media tools next to the app or somewhere on `PATH`. The app also checks the current user's Desktop for `yt-dlp.exe`.

## Build and run

```powershell
dotnet restore MonoDrop.csproj
dotnet build MonoDrop.csproj -c Release
dotnet run --project MonoDrop.csproj -c Release
```

The checks are a small executable test harness:

```powershell
dotnet run --project checks/Checks.csproj -c Release
```

The visual check opens the real WPF views with local fixtures and saves screenshots under `dist/screenshots`:

```powershell
dotnet run --project checks/visual/VisualCheck.csproj -c Release
```

These checks do not verify downloads against live services.

## Build the Windows installer

Run these steps on Windows with an internet connection:

1. Install the .NET 10 SDK and Inno Setup 6.
2. Download and verify the external runtime tools:

   ```powershell
   .\installer\prepare-runtime.ps1
   ```

3. Publish the app and create the installer:

   ```powershell
   .\installer\build-installer.ps1
   ```

The installer is written to `artifacts/installer/MONODROP-Setup-x64.exe`. The runtime downloads are hash-checked and staged under the ignored `artifacts` directory; they are not committed to Git. Self-contained publishing may need NuGet access. To build an installer that requires the .NET Desktop Runtime on the target machine, use `-FrameworkDependent`.

## Privacy and security

MONODROP has no telemetry and does not send download history to the project. Links and media requests go directly to the source services needed for analysis and downloads. Settings are stored under `%LOCALAPPDATA%\MonoDrop`; downloads go to the folder selected in the app. See [PRIVACY.md](PRIVACY.md) for the current data-handling notes and [DESIGN.md](DESIGN.md) for interface guidelines.

The app validates public HTTP/HTTPS URLs, rejects local and private network destinations, and launches external tools with structured arguments rather than a shell command. These checks reduce risk but do not isolate the app from malicious remote services or a hostile local process.

## Project status

This repository is a work in progress. Live downloads, platform compatibility, and installer generation depend on external services and tools and must be checked on the target Windows system.

The project is intended to use GPL-3.0-or-later. The full license text must be added before any public release. Until then, this private repository does not grant redistribution rights.
