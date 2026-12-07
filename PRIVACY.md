# MONODROP privacy notes

This document describes the app's current data handling. Review it whenever these behaviors change. It is a technical summary, not a substitute for legal advice or a complete privacy policy.

## Data stored on the device

- Preferences are stored in `%LOCALAPPDATA%\MonoDrop\settings.json`.
- Links, metadata, and thumbnails are processed to identify media. The source service receives the requests needed for analysis and downloads.
- Media is saved to the output folder selected by the user.
- Activity history exists only for the current app session.
- Set tracklists, source labels, and short text evidence remain in memory while the current set is open. The app does not save viewed sets or manual track edits automatically. Export a tracklist if you want to keep it.
- MONODROP does not read browser profiles or cookie files. Content that requires sign-in is unsupported.

## Collection and retention

The app has no telemetry and does not send download history to the maintainer. Requests go to the media source and other services required to retrieve that media; MONODROP does not operate a service that receives those links or downloads. Windows and source services may keep their own records.

Track analysis starts only when you select **Analyze tracks**. It requests public chapters, descriptions, and comments from the media source, then downloads temporary audio and sends short audio fingerprints to Shazam through the bundled ShazamIO helper, even if text sources already found tracks. The source URL is used by yt-dlp to retrieve the audio; no API key is needed. Playing a preview may fetch only a short section if the full audio is not already cached. After track analysis finds songs, the app sends their artist and title to public YouTube and SoundCloud searches to suggest downloadable recordings; the manual search button can repeat this. The app removes temporary audio and preview files on normal exit when the files are no longer in use.

To remove local preferences, close the app and delete `settings.json`. Older versions may have created a `sets` folder beside that file; it can be removed after exporting any manual edits you want to keep. Remove downloaded files from the selected output folder.

For questions or corrections, [open an issue](https://github.com/nskge/MonoDrop/issues).
