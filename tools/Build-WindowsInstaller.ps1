param(
    [string]$Payload = 'artifacts/windows',
    [string]$Output = '.'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $repo 'VERSION') -Raw).Trim()
if ($version -notmatch '^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})$') { throw 'Invalid VERSION.' }
$root = (Resolve-Path -LiteralPath $Payload).Path
$out = (Resolve-Path -LiteralPath $Output).Path
if ($out.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or $out -eq $root) { throw 'Output must be outside the payload.' }
$manifest = Join-Path $root 'update-files.json'
$ownedList = Join-Path $root 'installer-owned-files.txt'
$required = @('Desktop.exe','Desktop.dll','Desktop.deps.json','Desktop.runtimeconfig.json','StudioCore.dll','hostfxr.dll','coreclr.dll','StreamSys32.WindowCapture.dll','Microsoft.Playwright.dll','.playwright/node/win32_x64/node.exe','.playwright/package/cli.js')
foreach ($relative in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $root $relative) -PathType Leaf)) { throw "Missing self-contained payload file: $relative" }
}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $root 'Desktop.dll')).Version.ToString(3) -ne $version) { throw 'Payload version does not match VERSION.' }
# Package only the verified CEF client, independent of the large SDK.
& (Join-Path $PSScriptRoot 'Prepare-CefClient.ps1') -Payload $root
# Install the exact headless shell revision selected by the published Playwright driver.
# Keep it inside the owned payload so clean installs and in-app updates are self-contained.
$browserRoot = Join-Path $root 'browser-runtime'
if (Test-Path -LiteralPath $browserRoot) { throw 'Build from a clean payload; browser-runtime already exists.' }
$previousBrowserPath = $env:PLAYWRIGHT_BROWSERS_PATH
try {
    $env:PLAYWRIGHT_BROWSERS_PATH = $browserRoot
    & (Join-Path $root '.playwright/node/win32_x64/node.exe') (Join-Path $root '.playwright/package/cli.js') install chromium --only-shell
    if ($LASTEXITCODE -ne 0) { throw 'Bundled Chromium download failed.' }
} finally {
    $env:PLAYWRIGHT_BROWSERS_PATH = $previousBrowserPath
}
$links = Join-Path $browserRoot '.links'
if (Test-Path -LiteralPath $links) { Remove-Item -LiteralPath $links -Recurse -Force }
if (@(Get-ChildItem -LiteralPath $browserRoot -Directory -Filter 'chromium_headless_shell-*').Count -ne 1) { throw 'Expected one pinned Chromium headless shell.' }
# Verify the exact packaged executable can render before compiling the installer.
$browserTest = Start-Process -FilePath (Join-Path $root 'Desktop.exe') -ArgumentList '--verify-browser' -PassThru
try {
    if (!$browserTest.WaitForExit(60000)) { $browserTest.Kill(); throw 'Bundled browser smoke test timed out.' }
    if ($browserTest.ExitCode -ne 0) { throw 'Bundled browser smoke test failed.' }
} finally { $browserTest.Dispose() }
# Chromium can create debug.log beside its Windows executable despite logging flags.
# Reserve exactly that generated file in the normal owned manifest, even if the
# build-machine smoke run did not generate it. Never package actual browser logs.
$shells = @(Get-ChildItem -LiteralPath $browserRoot -Recurse -File -Filter 'chrome-headless-shell.exe')
if ($shells.Count -ne 1) { throw 'Expected one bundled Chromium executable.' }
$debugLog = Join-Path $shells[0].DirectoryName 'debug.log'
[IO.File]::WriteAllBytes($debugLog, [byte[]]@())
$items = @(Get-ChildItem -LiteralPath $root -Recurse -Force)
if ($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Reparse points are not allowed in the installer payload.' }
$files = @($items | Where-Object { !$_.PSIsContainer -and $_.FullName -ne $manifest -and $_.FullName -ne $ownedList })
if ($files.Count -lt 5 -or $files.Count -gt 4094) { throw 'Unexpected payload file count.' }
if (($files | Measure-Object -Property Length -Sum).Sum -gt 1GB) { throw 'Payload exceeds updater expanded-size limit.' }
$names = @($files | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\','/') } | Sort-Object)
foreach ($name in $names) {
    if ($name.Length -gt 220) { throw "Updater path too long: $name" }
    foreach ($part in $name.Split('/')) {
        if ($part -notmatch '^[a-zA-Z0-9_.-]+$' -or $part -in @('.','..') -or $part.EndsWith('.') -or $part.Split('.')[0] -match '^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$') { throw "Invalid updater path: $name" }
    }
}
$names = @($names + 'installer-owned-files.txt' | Sort-Object)
@($names + 'update-files.json') | Set-Content -LiteralPath $ownedList -Encoding ascii
ConvertTo-Json -InputObject $names -Compress | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
$zip = Join-Path $out 'Stream-sys32-Windows-x64.zip'
$setup = Join-Path $out 'Stream-sys32-Setup-x64.exe'
if ((Test-Path $zip) -or (Test-Path $setup)) { throw 'Remove old build outputs before packaging.' }
[IO.Compression.ZipFile]::CreateFromDirectory($root,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
if ((Get-Item $zip).Length -gt 512MB) { throw 'Update ZIP exceeds existing updater size limit.' }
$iscc = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) { throw 'Inno Setup 6 is required. Install it before running the packaging script.' }
& $iscc "/DAppVersion=$version" "/DPayloadDir=$root" "/DOutputFolder=$out" (Join-Path $repo 'installer/Stream-sys32.iss')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Installer compilation failed.' }
Write-Host "Built installer and updater ZIP for v$version."
