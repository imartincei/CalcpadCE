# Build a portable (no-installer) Windows build of CalcpadCE.
#
# Publishes Calcpad.Server via sync-bundled-server.mjs, runs `tauri build
# --no-bundle`, then stages the exe and bundle.resources from their source
# paths into a flat folder and zips it. Resources are not taken from Tauri's
# build-time copy: since Cargo 1.100 it lands in target\...\release\build\.

param(
    [string]$Rid = 'win-x64',
    [string]$Target = 'x86_64-pc-windows-msvc'
)

$ErrorActionPreference = 'Stop'
$ScriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot    = Resolve-Path (Join-Path $ScriptDir '..\..\..')
$SyncScript  = Join-Path $RepoRoot 'Calcpad.Web\frontend\vscode-calcpad\scripts\sync-bundled-server.mjs'
$BinariesDir = Join-Path $ScriptDir 'src-tauri\binaries'
$BuildVersion = node (Join-Path $ScriptDir '../../../tools/version.mjs')
if ($LASTEXITCODE -ne 0) { throw 'Version resolution failed' }
$ReleaseDir  = Join-Path $ScriptDir "src-tauri\target\$Target\release"
$OutputDir   = Join-Path $ScriptDir 'src-tauri\target\portable'
$StageDir    = Join-Path $OutputDir 'CalcpadCE-portable-win64'
$ZipPath     = Join-Path $OutputDir "CalcpadCE-portable-$BuildVersion.zip"

Write-Host ">> Cargo target: $Target"
Write-Host ">> .NET RID:     $Rid"

New-Item -ItemType Directory -Force -Path $BinariesDir | Out-Null
node $SyncScript "--target=$BinariesDir" "--rid=$Rid" '--configuration=Release' '--keep-skia-natives'
if ($LASTEXITCODE -ne 0) { throw 'Sidecar publishing failed' }

# After the sync: it prunes anything it does not recognise from the target.
Copy-Item (Join-Path $RepoRoot 'THIRD-PARTY-NOTICES.txt') -Destination $BinariesDir -Force
Copy-Item (Join-Path $RepoRoot 'LICENSE') -Destination (Join-Path $BinariesDir 'LICENSE.txt') -Force

Push-Location $ScriptDir
try {
    node desktop.mjs build --sidecar-staged --target $Target --no-bundle
    if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
}
finally {
    Pop-Location
}

if (-not (Test-Path $ReleaseDir)) {
    throw "Expected release output at $ReleaseDir"
}

Remove-Item -Recurse -Force $StageDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

Copy-Item (Join-Path $ReleaseDir 'calcpad-desktop.exe') -Destination (Join-Path $StageDir 'CalcpadCE.exe')
Copy-Item (Join-Path $ReleaseDir 'version.txt') -Destination $StageDir

# Mirrors bundle.resources in tauri.conf.json + tauri.windows.conf.json.
$resourceFiles = '*.dll', '*.html', 'Calcpad.Server.exe', 'Calcpad.Server.deps.json',
    'Calcpad.Server.runtimeconfig.json', 'Calcpad.Server.staticwebassets.endpoints.json',
    'Cli.exe', 'Cli.deps.json', 'Cli.runtimeconfig.json', 'Settings.xml',
    'appsettings.json', 'THIRD-PARTY-NOTICES.txt', 'LICENSE.txt'
foreach ($pattern in $resourceFiles) {
    Copy-Item -Path (Join-Path $BinariesDir $pattern) -Destination $StageDir
}
foreach ($sub in 'bg', 'zh', 'doc', 'Fonts') {
    Copy-Item -Recurse -Path (Join-Path $BinariesDir $sub) -Destination (Join-Path $StageDir $sub)
}
Copy-Item -Recurse -Path (Join-Path $ScriptDir 'src-tauri\agent-docs') -Destination (Join-Path $StageDir 'agent-docs')

foreach ($required in 'CalcpadCE.exe', 'Calcpad.Server.exe', 'Calcpad.Server.dll', 'Cli.exe', 'Cli.dll', 'template.html') {
    if (-not (Test-Path (Join-Path $StageDir $required))) {
        throw "Portable staging is missing $required"
    }
}

Remove-Item -Force $ZipPath -ErrorAction SilentlyContinue
Compress-Archive -Path $StageDir -DestinationPath $ZipPath -Force
Remove-Item -Recurse -Force $StageDir

Write-Host ">> Portable zip: $ZipPath"
