# MONODROP privacy notes

This document describes the app's current data handling. Review it whenever these behaviors change. It is a technical summary, not a substitute for legal advice or a complete privacy policy.

## Data stored on the device

- Preferences are stored in `%LOCALAPPDATA%\MonoDrop\settings.json`.
- Links, metadata, and thumbnails are processed to identify media. The source service receives the requests needed for analysis and downloads.
- Media is saved to the output folder selected by the user.
- Activity history exists only for the current app session.
- MONODROP does not read browser profiles or cookie files. Content that requires sign-in is unsupported.

## Collection and retention

The app has no telemetry and does not send download history to the maintainer. Requests go to the media source and other services required to retrieve that media; MONODROP does not operate a service that receives those links or downloads. Windows and source services may keep their own records.

To remove local preferences, close the app and delete `settings.json`. Remove downloaded files from the selected output folder.

## Before distribution

Add a project contact, select a project license, and review these notes against the release build. Do not commit personal settings, logs, downloads, or private test data. Keep third-party license notices with any bundled tools.
