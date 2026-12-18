# Build MONODROP

## Windows desktop app

Building requires Windows and the .NET 10 SDK. When running from source, place yt-dlp and FFmpeg beside the built app or on `PATH`. Place `deno.exe` beside `yt-dlp.exe` for full YouTube extraction support. To use optional audio track recognition, also place a built `set-recognizer.exe` beside the app.

```powershell
dotnet build MonoDrop.csproj -c Release
dotnet run --project MonoDrop.csproj -c Release
```

## Portable Windows package

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-portable.ps1
```

The script downloads pinned yt-dlp, FFmpeg, and Deno builds, verifies their SHA-256 hashes, builds the free set recognizer from pinned Python dependencies in `tools/set-recognizer-requirements.txt`, publishes a self-contained Windows app, and writes `artifacts/release/v<version>/MONODROP-Windows-x64.zip` plus `SHA256SUMS.txt`. The ZIP includes third-party license notices. Building the recognizer requires `uv` with Python 3.12, or a Python 3.12 installation available through `py`; the portable app does not require Python on the user's machine. Bump the project version before running this script for a new release; the script refuses to overwrite an existing release.

## Checks

```powershell
dotnet run --project checks/Checks.csproj -c Release
dotnet run --project checks/visual/VisualCheck.csproj -c Release
```

Visual screenshots use local fixtures and do not verify downloads from external services.
