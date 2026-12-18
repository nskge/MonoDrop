$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\runtime"))
$toolRoot = [IO.Path]::GetFullPath((Join-Path $artifactRoot "tools"))
$cacheRoot = [IO.Path]::GetFullPath((Join-Path $artifactRoot "tool-cache"))
$separator = [IO.Path]::DirectorySeparatorChar
if (-not $toolRoot.StartsWith($artifactRoot.TrimEnd($separator) + $separator, [StringComparison]::OrdinalIgnoreCase) -or
    -not $cacheRoot.StartsWith($artifactRoot.TrimEnd($separator) + $separator, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Tool staging folders are outside the authorized artifacts directory."
}

$ytDlpVersion = "2026.11.23"
$ytDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/download/$ytDlpVersion/yt-dlp.exe"
$ytDlpSha256 = "622ed48023cac1daa52a3bf3a6ac38f03514de214b5f0fa069389fd0f6d17e5c"
$ytDlpLicensesUrl = "https://raw.githubusercontent.com/yt-dlp/yt-dlp/$ytDlpVersion/THIRD_PARTY_LICENSES.txt"
$ytDlpLicenseUrl = "https://raw.githubusercontent.com/yt-dlp/yt-dlp/$ytDlpVersion/LICENSE"
$ytDlpLicenseSha256 = "7e12e5df4bae12cb21581ba157ced20e1986a0508dd10d0e8a4ab9a4cf94e85c"
$lgplLicenseUrl = "https://www.gnu.org/licenses/lgpl-3.0.txt"
$lgplLicenseSha256 = "e3a994d82e644b03a792a930f574002658412f62407f5fee083f2555c5f23118"
$gplLicenseUrl = "https://www.gnu.org/licenses/gpl-3.0.txt"
$gplLicenseSha256 = "3972dc9744f6499f0f9b2dbf76696f2ae7ad8af9b23dde66d6af86c9dfb36986"

$ffmpegBuildTag = "autobuild-2026-11-30-12-45"
$ffmpegAsset = "ffmpeg-N-129410-g7deb6639f9-win64-lgpl-shared.zip"
$ffmpegReleaseUrl = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/$ffmpegBuildTag"
$ffmpegChecksumsUrl = "$ffmpegReleaseUrl/checksums.sha256"
$ffmpegChecksumsSha256 = "12562bc1a450a00acd788df0968a0c7178925c2c55f96148fef061206a7a391b"
$denoVersion = "2.9.8"
$denoAsset = "deno-x86_64-pc-windows-msvc.zip"
$denoUrl = "https://github.com/denoland/deno/releases/download/v$denoVersion/$denoAsset"
$denoSha256 = "cba84b26e0df5ae7f74fc66b86a95b866872a86292ebd84fa1e959927edd93bf"
$denoLicenseUrl = "https://raw.githubusercontent.com/denoland/deno/v$denoVersion/LICENSE.md"
$denoLicenseSha256 = "f62497fffecc0852960c8d3e6934b9db86d16396e9b604072e923892cae3a588"

New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
$ytDlpPath = Join-Path $cacheRoot "yt-dlp.exe"
$licensePath = Join-Path $cacheRoot "yt-dlp-THIRD_PARTY_LICENSES.txt"
$ytDlpLicensePath = Join-Path $cacheRoot "yt-dlp-LICENSE.txt"
$lgplLicensePath = Join-Path $cacheRoot "LGPL-3.0.txt"
$gplLicensePath = Join-Path $cacheRoot "GPL-3.0.txt"
$checksumsPath = Join-Path $cacheRoot "ffmpeg-checksums.sha256"
$ffmpegZip = Join-Path $cacheRoot $ffmpegAsset
$denoZip = Join-Path $cacheRoot "deno-$denoVersion-$denoAsset"
$denoLicense = Join-Path $cacheRoot "deno-LICENSE-v$denoVersion.md"

if (-not (Test-Path -LiteralPath $ytDlpPath) -or (Get-FileHash -LiteralPath $ytDlpPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $ytDlpSha256) {
    Invoke-WebRequest -Uri $ytDlpUrl -OutFile $ytDlpPath -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $ytDlpPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $ytDlpSha256) {
    throw "yt-dlp SHA-256 verification failed; the executable was rejected."
}
Invoke-WebRequest -Uri $ytDlpLicensesUrl -OutFile $licensePath -UseBasicParsing
foreach ($license in @(
    @{ Url = $ytDlpLicenseUrl; Path = $ytDlpLicensePath; Hash = $ytDlpLicenseSha256 },
    @{ Url = $lgplLicenseUrl; Path = $lgplLicensePath; Hash = $lgplLicenseSha256 },
    @{ Url = $gplLicenseUrl; Path = $gplLicensePath; Hash = $gplLicenseSha256 }
)) {
    if (-not (Test-Path -LiteralPath $license.Path) -or (Get-FileHash -LiteralPath $license.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $license.Hash) {
        Invoke-WebRequest -Uri $license.Url -OutFile $license.Path -UseBasicParsing
    }
    if ((Get-FileHash -LiteralPath $license.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $license.Hash) {
        throw "Third-party license hash verification failed: $($license.Path)"
    }
}

Invoke-WebRequest -Uri $ffmpegChecksumsUrl -OutFile $checksumsPath -UseBasicParsing
if ((Get-FileHash -LiteralPath $checksumsPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $ffmpegChecksumsSha256) {
    throw "FFmpeg official checksum list failed verification; the package was rejected."
}
$checksumText = [IO.File]::ReadAllText($checksumsPath)
$escapedName = [Regex]::Escape($ffmpegAsset)
$checksumMatch = [Regex]::Match($checksumText, "(?im)^\s*([a-f0-9]{64})\s+\*?$escapedName\s*$")
if (-not $checksumMatch.Success) { throw "The verified list does not contain the expected FFmpeg package." }
$ffmpegSha256 = $checksumMatch.Groups[1].Value.ToLowerInvariant()
if (-not (Test-Path -LiteralPath $ffmpegZip) -or (Get-FileHash -LiteralPath $ffmpegZip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $ffmpegSha256) {
    Invoke-WebRequest -Uri "$ffmpegReleaseUrl/$ffmpegAsset" -OutFile $ffmpegZip -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $ffmpegZip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $ffmpegSha256) {
    throw "FFmpeg package SHA-256 verification failed; the package was rejected."
}
if (-not (Test-Path -LiteralPath $denoZip) -or (Get-FileHash -LiteralPath $denoZip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $denoSha256) {
    Invoke-WebRequest -Uri $denoUrl -OutFile $denoZip -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $denoZip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $denoSha256) {
    throw "Deno SHA-256 verification failed; the executable was rejected."
}
if (-not (Test-Path -LiteralPath $denoLicense) -or (Get-FileHash -LiteralPath $denoLicense -Algorithm SHA256).Hash.ToLowerInvariant() -ne $denoLicenseSha256) {
    Invoke-WebRequest -Uri $denoLicenseUrl -OutFile $denoLicense -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $denoLicense -Algorithm SHA256).Hash.ToLowerInvariant() -ne $denoLicenseSha256) {
    throw "Deno license hash verification failed."
}

# Remove only the explicitly scoped generated tool staging directory.
if (Test-Path -LiteralPath $toolRoot) { Remove-Item -LiteralPath $toolRoot -Recurse -Force }
New-Item -ItemType Directory -Path $toolRoot -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $toolRoot "licenses") -Force | Out-Null
Copy-Item -LiteralPath $ytDlpPath -Destination (Join-Path $toolRoot "yt-dlp.exe") -Force
Copy-Item -LiteralPath $licensePath -Destination (Join-Path $toolRoot "licenses\yt-dlp-THIRD_PARTY_LICENSES.txt") -Force
Copy-Item -LiteralPath $ytDlpLicensePath -Destination (Join-Path $toolRoot "licenses\yt-dlp-LICENSE.txt") -Force
Copy-Item -LiteralPath $lgplLicensePath -Destination (Join-Path $toolRoot "licenses\LGPL-3.0.txt") -Force
Copy-Item -LiteralPath $gplLicensePath -Destination (Join-Path $toolRoot "licenses\GPL-3.0.txt") -Force

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($ffmpegZip)
try {
    $binEntries = @()
    foreach ($entry in $archive.Entries) {
        $normalized = $entry.FullName.Replace('\', '/')
        $segments = $normalized.Split('/')
        if ($normalized.StartsWith('/') -or $segments -contains '..') { throw "The FFmpeg archive contains an unsafe path." }
        if ($normalized -match '(?i)(^|/)bin/(ffmpeg\.exe|ffprobe\.exe|[^/]+\.dll)$') { $binEntries += $entry }
    }
    foreach ($required in @("ffmpeg.exe", "ffprobe.exe")) {
        if (-not ($binEntries | Where-Object { [IO.Path]::GetFileName($_.FullName) -ieq $required })) {
            throw "The FFmpeg package does not contain $required."
        }
    }
    foreach ($entry in $binEntries) {
        $name = [IO.Path]::GetFileName($entry.FullName)
        $destination = Join-Path $toolRoot $name
        $inputStream = $entry.Open()
        try {
            $outputStream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $inputStream.CopyTo($outputStream) }
            finally { $outputStream.Dispose() }
        }
        finally { $inputStream.Dispose() }
    }
}
finally { $archive.Dispose() }
$denoArchive = [IO.Compression.ZipFile]::OpenRead($denoZip)
try {
    if ($denoArchive.Entries.Count -ne 1 -or $denoArchive.Entries[0].FullName -cne "deno.exe" -or
        $denoArchive.Entries[0].Length -gt 120MB) { throw "The Deno archive contains unexpected files." }
    $inputStream = $denoArchive.Entries[0].Open()
    try {
        $outputStream = [IO.File]::Open((Join-Path $toolRoot "deno.exe"), [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $inputStream.CopyTo($outputStream) }
        finally { $outputStream.Dispose() }
    }
    finally { $inputStream.Dispose() }
}
finally { $denoArchive.Dispose() }
Copy-Item -LiteralPath $denoLicense -Destination (Join-Path $toolRoot "licenses\deno-LICENSE.md") -Force
$denoOutput = & (Join-Path $toolRoot "deno.exe") --version
if ($LASTEXITCODE -ne 0 -or $denoOutput[0] -notmatch "^deno $([Regex]::Escape($denoVersion)) ") {
    throw "The bundled Deno runtime did not pass its version check."
}

$previousErrorActionPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $licenseOutput = (& (Join-Path $toolRoot "ffmpeg.exe") -L 2>&1 | ForEach-Object { $_.ToString() }) -join [Environment]::NewLine
    $licenseExitCode = $LASTEXITCODE
}
finally { $ErrorActionPreference = $previousErrorActionPreference }
if ($licenseExitCode -ne 0 -or $licenseOutput -notmatch '(?i)LGPL|Lesser General Public License') {
    throw "The FFmpeg LGPL variant could not be confirmed by the executable."
}
[IO.File]::WriteAllText((Join-Path $toolRoot "licenses\ffmpeg-license-output.txt"), $licenseOutput, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $toolRoot "licenses\RUNTIME-SOURCES.txt"), @"
MONODROP bundled runtime manifest

yt-dlp $ytDlpVersion
Source/release: https://github.com/yt-dlp/yt-dlp/releases/tag/$ytDlpVersion
SHA-256: $ytDlpSha256
Third-party license notice: licenses/yt-dlp-THIRD_PARTY_LICENSES.txt
yt-dlp license: licenses/yt-dlp-LICENSE.txt

FFmpeg LGPL shared build, release tag $ffmpegBuildTag
Source/build project: https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/$ffmpegBuildTag
FFmpeg source revision: N-129410-g7deb6639f9
Artifact: $ffmpegAsset
SHA-256: $ffmpegSha256
The exact license identification printed by the bundled ffmpeg.exe is in licenses/ffmpeg-license-output.txt.
The LGPL v3 and GPL v3 license texts are in licenses/LGPL-3.0.txt and licenses/GPL-3.0.txt.
The build's source and dependency references are published by FFmpeg-Builds in the pinned release.

Deno $denoVersion
Source/release: https://github.com/denoland/deno/releases/tag/v$denoVersion
Artifact: $denoAsset
SHA-256: $denoSha256
MIT license: licenses/deno-LICENSE.md
"@, [Text.UTF8Encoding]::new($false))

Write-Host "Verified runtime staged in artifacts\runtime\tools. Executables are not added to Git."
