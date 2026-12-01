# Build MONODROP

## Windows desktop app

Building requires Windows and the .NET 10 SDK. When running from source, place yt-dlp and FFmpeg beside the built app or on `PATH`.

```powershell
dotnet build MonoDrop.csproj -c Release
dotnet run --project MonoDrop.csproj -c Release
```

## Portable Windows package

```powershell
.\tools\build-portable.ps1
```

The script downloads pinned yt-dlp and FFmpeg builds, verifies their SHA-256 hashes, publishes a self-contained Windows app, and writes `artifacts/release/MONODROP-Windows-x64.zip` plus `SHA256SUMS.txt`. The ZIP includes third-party license notices.

## Checks

```powershell
dotnet run --project checks/Checks.csproj -c Release
dotnet run --project checks/visual/VisualCheck.csproj -c Release
```

Visual screenshots use local fixtures and do not verify downloads from external services.
