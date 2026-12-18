$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = [xml](Get-Content -LiteralPath (Join-Path $repoRoot "MonoDrop.csproj") -Raw)
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid application version for release packaging." }
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\portable"))
$releaseRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\release\v$version"))
$stage = Join-Path $artifactRoot ([guid]::NewGuid().ToString("N"))
$publish = Join-Path $stage "publish"
$package = Join-Path $stage "package"
$runtime = Join-Path $repoRoot "artifacts\runtime\tools"
$zip = Join-Path $releaseRoot "MONODROP-Windows-x64.zip"
$stagedRelease = Join-Path $stage "v$version"
$stagedZip = Join-Path $stagedRelease "MONODROP-Windows-x64.zip"
$stagedHashes = Join-Path $stagedRelease "SHA256SUMS.txt"

if (-not $stage.StartsWith($artifactRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    -not $releaseRoot.StartsWith($repoRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Package staging is outside the project artifacts directory."
}
if (Test-Path -LiteralPath $releaseRoot) {
    throw "Release v$version already exists. Bump the project version before building another release."
}

& (Join-Path $PSScriptRoot "prepare-runtime.ps1")
if ($LASTEXITCODE -ne 0) { throw "Runtime preparation failed." }
& (Join-Path $PSScriptRoot "build-set-recognizer.ps1")
if ($LASTEXITCODE -ne 0) { throw "Free recognizer build failed." }

New-Item -ItemType Directory -Path $publish, $package, $stagedRelease -Force | Out-Null
dotnet publish (Join-Path $repoRoot "MonoDrop.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o $publish
if ($LASTEXITCODE -ne 0) { throw "App publish failed (exit code $LASTEXITCODE)." }

Get-ChildItem -LiteralPath $publish -File | Where-Object { $_.Extension -ne ".pdb" } | Copy-Item -Destination $package -Force
Get-ChildItem -LiteralPath $runtime -File | Copy-Item -Destination $package -Force
Copy-Item -LiteralPath (Join-Path $runtime "licenses") -Destination $package -Recurse -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "LICENSE") -Destination (Join-Path $package "LICENSE.txt") -Force
$licenses = Join-Path $package "licenses"
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Fonts\inter-OFL.txt") -Destination (Join-Path $licenses "Inter-OFL.txt") -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Fonts\jetbrainsmono-OFL.txt") -Destination (Join-Path $licenses "JetBrainsMono-OFL.txt") -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Icons\LICENSE-lucide.txt") -Destination (Join-Path $licenses "Lucide-LICENSE.txt") -Force
[IO.File]::WriteAllText((Join-Path $package "README.txt"), "MONODROP for Windows x64`nRun MonoDrop.exe. Keep all extracted files together.`nSource and updates: https://github.com/nskge/MonoDrop`n", [Text.UTF8Encoding]::new($false))

Compress-Archive -Path (Join-Path $package "*") -DestinationPath $stagedZip -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $stagedZip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($stagedHashes, "$hash  MONODROP-Windows-x64.zip`n", [Text.UTF8Encoding]::new($false))
if (Test-Path -LiteralPath $releaseRoot) { throw "Release v$version appeared during the build; refusing to overwrite it." }
New-Item -ItemType Directory -Path (Split-Path $releaseRoot -Parent) -Force | Out-Null
[IO.Directory]::Move($stagedRelease, $releaseRoot)
Write-Host "Portable package: $zip"
Write-Host "SHA-256: $hash"
