$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\portable"))
$releaseRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\release"))
$stage = Join-Path $artifactRoot ([guid]::NewGuid().ToString("N"))
$publish = Join-Path $stage "publish"
$package = Join-Path $stage "package"
$runtime = Join-Path $repoRoot "artifacts\runtime\tools"
$zip = Join-Path $releaseRoot "MONODROP-Windows-x64.zip"

if (-not $stage.StartsWith($artifactRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    -not $releaseRoot.StartsWith($repoRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Package staging is outside the project artifacts directory."
}

& (Join-Path $PSScriptRoot "prepare-runtime.ps1")
if ($LASTEXITCODE -ne 0) { throw "Runtime preparation failed." }

New-Item -ItemType Directory -Path $publish, $package, $releaseRoot -Force | Out-Null
dotnet publish (Join-Path $repoRoot "MonoDrop.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publish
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

Compress-Archive -Path (Join-Path $package "*") -DestinationPath $zip -CompressionLevel Optimal -Force
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $releaseRoot "SHA256SUMS.txt"), "$hash  MONODROP-Windows-x64.zip`n", [Text.UTF8Encoding]::new($false))
Write-Host "Portable package: $zip"
Write-Host "SHA-256: $hash"
