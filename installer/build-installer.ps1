param(
    [ValidateSet("win-x64")]
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\installer"))
$payload = [IO.Path]::GetFullPath((Join-Path $artifactRoot "payload"))
$runtimeTools = [IO.Path]::GetFullPath((Join-Path $artifactRoot "tools"))
$output = $artifactRoot
$project = Join-Path $repoRoot "MonoDrop.csproj"
$separator = [IO.Path]::DirectorySeparatorChar
if (-not $payload.StartsWith($artifactRoot.TrimEnd($separator) + $separator, [StringComparison]::OrdinalIgnoreCase)) {
    throw "The publish folder is outside the authorized artifacts directory."
}
foreach ($required in @("yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe")) {
    if (-not (Test-Path -LiteralPath (Join-Path $runtimeTools $required) -PathType Leaf)) {
        throw "Verified runtime file missing: $required. Run .\installer\prepare-runtime.ps1 first."
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The .NET SDK was not found. Install the SDK required by this project and try again."
}

if (Test-Path -LiteralPath $payload) { Remove-Item -LiteralPath $payload -Recurse -Force }
New-Item -ItemType Directory -Path $payload -Force | Out-Null
if ($FrameworkDependent) {
    dotnet restore $project --ignore-failed-sources
    if ($LASTEXITCODE -ne 0) { throw ".NET restore failed (exit code $LASTEXITCODE)." }
    dotnet publish $project -c Release --no-restore -o $payload
} else {
    dotnet publish $project -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $payload
}
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }

# Bundle only the runtime staged by prepare-runtime.ps1 after pinned SHA-256 checks.
Get-ChildItem -LiteralPath $runtimeTools -File | Copy-Item -Destination $payload -Force
$runtimeLicenses = Join-Path $runtimeTools "licenses"
if (Test-Path -LiteralPath $runtimeLicenses -PathType Container) {
    Copy-Item -LiteralPath $runtimeLicenses -Destination $payload -Recurse -Force
}
$payloadLicenses = Join-Path $payload "licenses"
New-Item -ItemType Directory -Path $payloadLicenses -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Fonts\inter-OFL.txt") -Destination (Join-Path $payloadLicenses "Inter-OFL.txt") -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Fonts\jetbrainsmono-OFL.txt") -Destination (Join-Path $payloadLicenses "JetBrainsMono-OFL.txt") -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "Assets\Icons\LICENSE-lucide.txt") -Destination (Join-Path $payloadLicenses "Lucide-LICENSE.txt") -Force
Copy-Item -LiteralPath (Join-Path $repoRoot "LICENSE") -Destination (Join-Path $payload "LICENSE.txt") -Force

$compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue
if (-not $compiler) {
    foreach ($candidate in @(
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe")
    )) {
        if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            $compiler = @{ Source = $candidate }
            break
        }
    }
}
if (-not $compiler) {
    throw "The app was published to artifacts\installer\payload, but Inno Setup 6 was not found. Install it and run this script again to create the installer."
}

New-Item -ItemType Directory -Path $output -Force | Out-Null
& $compiler.Source (Join-Path $PSScriptRoot "MonoDrop.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed (exit code $LASTEXITCODE)." }
Write-Host "Instalador criado: $(Join-Path $output 'MONODROP-Setup-x64.exe')"
