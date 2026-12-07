$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$venv = Join-Path $repoRoot 'artifacts\build\set-recognizer-venv'
$toolRoot = Join-Path $repoRoot 'artifacts\runtime\tools'
$dist = Join-Path $repoRoot 'artifacts\build\set-recognizer-dist'
$work = Join-Path $repoRoot 'artifacts\build\set-recognizer-work'
$spec = Join-Path $repoRoot 'artifacts\build'
$python = Join-Path $venv 'Scripts\python.exe'
$pyinstaller = Join-Path $venv 'Scripts\pyinstaller.exe'
$requirements = Join-Path $PSScriptRoot 'set-recognizer-requirements.txt'
$uv = Get-Command uv -ErrorAction SilentlyContinue
if ($uv) {
    if (-not (Test-Path -LiteralPath $python)) {
        & $uv.Source venv --python 3.12 $venv
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the Python 3.12 build environment.' }
    }
    & $uv.Source pip sync --python $python $requirements
    if ($LASTEXITCODE -ne 0) { throw 'Could not install pinned recognition build dependencies.' }
} else {
    if (-not (Test-Path -LiteralPath $python)) {
        & py -3.12 -m venv $venv
        if ($LASTEXITCODE -ne 0) { throw 'Python 3.12 or uv is required to build the optional recognizer.' }
    }
    & $python -m pip install -r $requirements
    if ($LASTEXITCODE -ne 0) { throw 'Could not install pinned recognition build dependencies.' }
}

New-Item -ItemType Directory -Path $dist, $work, $toolRoot -Force | Out-Null
$previousErrorActionPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    & $pyinstaller --noconfirm --onefile --name set-recognizer --distpath $dist --workpath $work --specpath $spec (Join-Path $PSScriptRoot 'set-recognizer.py') 2>&1 | Out-Null
    $buildExitCode = $LASTEXITCODE
}
finally { $ErrorActionPreference = $previousErrorActionPreference }
if ($buildExitCode -ne 0) { throw 'Could not build set-recognizer.exe.' }
$built = Join-Path $dist 'set-recognizer.exe'
$ready = & $built --self-test
if ($LASTEXITCODE -ne 0 -or $ready -notmatch '"type":\s*"ready"') { throw 'Set recognizer self-test failed.' }
Copy-Item -LiteralPath $built -Destination (Join-Path $toolRoot 'set-recognizer.exe') -Force
$licenseRoot = Join-Path $toolRoot 'licenses'
New-Item -ItemType Directory -Path $licenseRoot -Force | Out-Null
$sitePackages = Join-Path $venv 'Lib\site-packages'
foreach ($package in Get-ChildItem -LiteralPath $sitePackages -Directory -Filter '*.dist-info') {
    foreach ($license in Get-ChildItem -LiteralPath $package.FullName -File | Where-Object { $_.Name -match '^(LICENSE|COPYING|NOTICE)' }) {
        $name = $package.Name + '-' + $license.Name
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $licenseRoot $name) -Force
    }
    $packageLicenses = Join-Path $package.FullName 'licenses'
    if (-not (Test-Path -LiteralPath $packageLicenses)) { continue }
    foreach ($license in Get-ChildItem -LiteralPath $packageLicenses -File -Recurse) {
        $name = $package.Name + '-' + $license.Name
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $licenseRoot $name) -Force
    }
}
@"
Set recognition helper
ShazamIO 0.9.0: https://github.com/shazamio/ShazamIO
shazamio-core 2.0.0: https://github.com/shazamio/shazamio-core
Dependency license files are included in this directory.
"@ | Set-Content -LiteralPath (Join-Path $licenseRoot 'SET-RECOGNIZER-SOURCES.txt') -Encoding utf8
Write-Host 'Free recognition helper staged in artifacts\runtime\tools.'
