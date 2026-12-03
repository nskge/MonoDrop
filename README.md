<p align="center">
  <img src="Assets/monodrop-logo.jpg" alt="MONODROP logo" width="108">
</p>

<h1 align="center">MONODROP</h1>

<p align="center">Review a link. Choose what to save. Keep everything in one place.</p>

<p align="center">
  <a href="https://github.com/nskge/MonoDrop/releases/latest">Download for Windows</a> |
  <a href="#getting-started">Getting started</a> |
  <a href="docs/BUILDING.md">Build from source</a>
</p>

<p align="center">
  <img src="docs/images/monodrop-home.png" alt="MONODROP desktop app on Windows" width="960">
</p>

## What it does

- Preview a public media link before starting a download.
- Browse a playlist and select the tracks you want.
- Identify songs inside a long video or DJ set from chapters, descriptions, comments, or optional audio recognition.
- Choose audio, video, or GIF output, quality, and destination folder.
- Follow progress, cancel a job, or retry it from the download queue.
- Use the interface in English or Brazilian Portuguese.

## Getting started

**Windows 10 or later · 64-bit**

1. Download **`MONODROP-Windows-x64.zip`** from the [Releases page](https://github.com/nskge/MonoDrop/releases/latest).
2. Right-click the ZIP and select **Extract All**.
3. Open the extracted folder and run **`MonoDrop.exe`**.

By default, downloads go to the **Downloads folder configured in Windows**, even if you moved it to another drive. You can choose a different folder in the app.

The package is portable. It includes .NET, yt-dlp, and FFmpeg, so there is no separate runtime or media-tool setup. Keep the extracted files together.

### About the Windows SmartScreen warning

Windows may show **"Windows protected your PC"** because this release is not digitally signed and is still new. This is an expected reputation warning for an unsigned app; it does not, by itself, prove whether a file is safe. Download only from this repository and compare the ZIP's SHA-256 with `SHA256SUMS.txt` on the release page:

```powershell
Get-FileHash .\MONODROP-Windows-x64.zip -Algorithm SHA256
```

If the hashes match and you trust the source, choose **More info → Run anyway**. Keep SmartScreen enabled. See [Microsoft's explanation of app reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).

## How to use it

1. Paste a public media link and select **Analyze**.
2. Review the result. For a playlist, select the tracks you want.
3. Choose the format and output folder, then start the download.

In video mode, choose **GIF** to turn a video (including a source presented as a GIF but delivered as video) into an animated `.gif` file. GIF has no audio and may be much larger than the source video.

### Identify tracks in a set

Analyze a public video or audio link, then choose **Identify set tracks**. MONODROP reads chapter markers and timestamped tracklists in the description. If neither contains tracks, it checks public comments. You can also check comments again, review or add tracks, jump to a timestamp, see unmapped intervals, and export or copy the tracklist. Progress is saved locally so you can reopen the same link later.

Audio recognition is optional. It uses [AudD's long-file API](https://docs.audd.io/enterprise/) and requires **your own AudD token**. The app shows an upper bound on billable audio chunks and asks before sending the public link. It never saves the token. A full scan samples roughly once a minute, less often on sets longer than three hours to stay within a 180-chunk limit; **Rescan largest gap** checks one more chunk. Audio scans support sets up to 12 hours. AudD may charge for usage. Results may be incomplete or wrong, especially in transitions or heavily altered music. Confidence labels are estimates, and the AudD score is not shown as a percentage of accuracy. Unknown time ranges remain visible for manual review.

MONODROP uses [yt-dlp](https://github.com/yt-dlp/yt-dlp) for supported public media. For public Spotify track, album, and playlist links, it reads the public metadata and searches YouTube for matching audio. **It does not extract audio from Spotify.** Automatic matching can pick a different recording, and long playlists may be shown only in part.

Private or sign-in-only content is not supported. Only save media you are allowed to access and download. Converting a low-quality source to a higher bitrate or lossless format cannot restore missing detail.

## Build and privacy

The desktop app is built with WPF and .NET 10. See [building instructions](docs/BUILDING.md) for source builds, tests, and the portable Windows package. MONODROP has no telemetry; settings stay on your device, and the activity history lasts only for the current session. See [privacy notes](PRIVACY.md) for details.

## License

MONODROP is licensed under [GPL-3.0-or-later](LICENSE). Bundled tools, fonts, and icons retain their own licenses; their notices are included in the Windows download.
