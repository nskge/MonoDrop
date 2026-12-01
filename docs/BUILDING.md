# Build MONODROP

## Windows desktop app

Building requires Windows and the .NET 10 SDK. Downloads also require yt-dlp and FFmpeg.

```powershell
dotnet build MonoDrop.csproj -c Release
dotnet run --project MonoDrop.csproj -c Release
```

To create a Windows installer, install Inno Setup 6 and run:

```powershell
.\installer\prepare-runtime.ps1
.\installer\build-installer.ps1
```

The scripts download fixed tool versions, verify their SHA-256 hashes, and write output under `artifacts/installer/`. Pass `-FrameworkDependent` to the second script to require an installed .NET Desktop Runtime instead of bundling it.

## Checks

```powershell
dotnet run --project checks/Checks.csproj -c Release
dotnet run --project checks/visual/VisualCheck.csproj -c Release
```

Visual screenshots use local fixtures and do not verify downloads from external services.
