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

The package is portable. It includes .NET, yt-dlp, FFmpeg, Deno for YouTube extraction, and the optional set recognizer, so there is no separate runtime or media-tool setup. Keep the extracted files together.

### About the Windows SmartScreen warning

Windows may show **"Windows protected your PC"** because this release is not digitally signed and is still new. This is an expected reputation warning for an unsigned app; it does not, by itself, prove whether a file is safe. Download only from this repository and compare the ZIP's SHA-256 with `SHA256SUMS.txt` on the release page:

```powershell
Get-FileHash .\MONODROP-Windows-x64.zip -Algorithm SHA256
```

If the hashes match and you trust the source, choose **More info → Run anyway**. Keep SmartScreen enabled. See [Microsoft's explanation of app reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).

## How to use it

1. Paste a public media link and select **Analyze**.
2. Review the result and, for a single link, press **Play preview** if you want to listen. For a playlist, select the tracks you want.
3. Choose the format and output folder, then start the download.

In video mode, choose **GIF** to turn a video (including a source presented as a GIF but delivered as video) into an animated `.gif` file. GIF has no audio and may be much larger than the source video.

### Identify tracks in a set

Analyze a public video or audio link, then choose **Analyze tracks** on the same page. This step is optional; you can download immediately without waiting for track identification. MONODROP checks YouTube chapter markers, timestamped descriptions, complete tracklists in public comments, and audio samples with the bundled [ShazamIO](https://github.com/shazamio/ShazamIO) helper. It checks every available source and combines the evidence, even when an earlier source found tracks. No account, API key, or payment is required. Audio analysis supports sets up to four hours and may take several minutes.

The timeline shows identified songs and unknown intervals. Clicking a segment selects its time; playback starts only when you press **Play preview**. Each result shows its sources and a simple confidence label, not an invented accuracy percentage. You can correct track names and times, mark a separate clip start and end, download that part, and copy or export the tracklist.

MONODROP searches public YouTube and SoundCloud recordings in the background and shows a matching link and thumbnail for review. Each track has its own preview and download actions; a strong recording match can be downloaded in full directly from its row, without selecting the track. **Download full set** saves the original media. **Download all identified tracks** becomes available when every track has a strong recording match or reliable clip bounds. If no recording is verified, a track with known boundaries can be cut from the set. Tracks without a safe end time need manual review before a batch download. A Spotify catalog listing is not treated as downloadable audio. Track analysis stays in memory for the current session; export the tracklist if you want to keep it. Audio recognition can miss obscure, altered, or overlapping songs. Its unofficial Shazam connection may be unavailable or rate limited; when that happens, MONODROP stops retrying and leaves unknown intervals for review.

MONODROP uses [yt-dlp](https://github.com/yt-dlp/yt-dlp) for supported public media. For public Spotify track, album, and playlist links, it reads the public metadata and searches YouTube for matching audio. **It does not extract audio from Spotify.** Automatic matching can pick a different recording, and long playlists may be shown only in part.
Audio downloads embed available source metadata. MP3, M4A, OPUS, FLAC, and AIFF also embed artwork when the public source provides a thumbnail. WAV, AAC, and Original do not reliably embed artwork. Check title, artist, album, and genre before adding music to a DJ library: public videos may omit those fields or use a broad video category as the genre. Spotify links resolve to a public recording elsewhere, so its tags and artwork may describe that recording.
For DJ libraries, choose **AIFF** when you want uncompressed PCM audio with embedded artwork and text tags. WAV carries text tags but does not reliably carry artwork in rekordbox. Converting a compressed source to AIFF does not restore lost detail.

Private or sign-in-only content is not supported. Only save media you are allowed to access and download. Converting a low-quality source to a higher bitrate or lossless format cannot restore missing detail.

## Build and privacy

The desktop app is built with WPF and .NET 10. See [building instructions](docs/BUILDING.md) for source builds, tests, and the portable Windows package. MONODROP has no telemetry; settings stay on your device, and the activity history lasts only for the current session. See [privacy notes](PRIVACY.md) for details.

## License

MONODROP is licensed under [GPL-3.0-or-later](LICENSE). Bundled tools, fonts, and icons retain their own licenses; their notices are included in the Windows download.
