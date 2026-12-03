# MONODROP privacy notes

This document describes the app's current data handling. Review it whenever these behaviors change. It is a technical summary, not a substitute for legal advice or a complete privacy policy.

## Data stored on the device

- Preferences are stored in `%LOCALAPPDATA%\MonoDrop\settings.json`.
- Links, metadata, and thumbnails are processed to identify media. The source service receives the requests needed for analysis and downloads.
- Media is saved to the output folder selected by the user.
- Activity history exists only for the current app session.
- Set tracklists, source labels, and short text evidence are stored under `%LOCALAPPDATA%\MonoDrop\sets` so a review can be resumed. These files can contain the public source URL and excerpts from descriptions or comments.
- MONODROP does not read browser profiles or cookie files. Content that requires sign-in is unsupported.

## Collection and retention

The app has no telemetry and does not send download history to the maintainer. Requests go to the media source and other services required to retrieve that media; MONODROP does not operate a service that receives those links or downloads. Windows and source services may keep their own records.

Set identification can request public comments from the source. Audio recognition is optional and requires confirmation before the source URL is sent to AudD. The AudD token is kept only in memory for that window and is not saved in settings, tracklists, or logs. AudD processes the linked media under its own privacy terms.

To remove local preferences and set reviews, close the app and delete `settings.json` and the `sets` folder. Remove downloaded files from the selected output folder.

For questions or corrections, [open an issue](https://github.com/nskge/MonoDrop/issues).
