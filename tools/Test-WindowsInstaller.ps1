param([string]$Output = '.')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run this destructive installer smoke test only on a disposable Windows GitHub Actions runner.' }
$out = (Resolve-Path -LiteralPath $Output).Path
$setup = Join-Path $out 'Stream-sys32-Setup-x64.exe'
$zip = Join-Path $out 'Stream-sys32-Windows-x64.zip'
$install = Join-Path $env:LOCALAPPDATA 'Programs\Stream-sys32'
$payload = Join-Path $install 'payload'
$data = Join-Path $env:LOCALAPPDATA 'Stream-sys32'
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Stream-sys32.Windows_is1'
if ((Test-Path $install) -or (Test-Path $reg)) { throw 'Expected a fresh disposable test user.' }
$work = Join-Path $env:RUNNER_TEMP ('ss32-installer-smoke-' + [guid]::NewGuid().ToString('N'))
function Run-Checked([string]$exe,[string[]]$argsList,[int]$timeoutMs=300000) {
    $proc = Start-Process -FilePath $exe -ArgumentList $argsList -PassThru
    try {
        if (!$proc.WaitForExit($timeoutMs)) { $proc.Kill(); throw "Process timed out: $exe" }
        if ($proc.ExitCode -ne 0) { throw "Process failed ($($proc.ExitCode)): $exe" }
    } finally { $proc.Dispose() }
}
try {
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    $sentinel = Join-Path $data 'installer-smoke-preserve.txt'
    Set-Content -LiteralPath $sentinel -Value 'user data' -Encoding utf8NoBOM
    $log = Join-Path $work 'install.log'
    New-Item -ItemType Directory -Path $work | Out-Null
    Run-Checked $setup @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-','/TASKS=desktopicon',('/LOG="' + $log + '"'))
    if (!(Test-Path -LiteralPath (Join-Path $payload 'Desktop.exe'))) { throw 'Application not installed.' }
    $extracted = Join-Path $work 'zip'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$extracted)
    $expected = @(Get-ChildItem -LiteralPath $extracted -Recurse -File -Force)
    $actual = @(Get-ChildItem -LiteralPath $payload -Recurse -File -Force)
    if ($expected.Count -ne $actual.Count) { throw 'Installer and update ZIP file counts differ.' }
    foreach ($file in $expected) {
        $relative = [IO.Path]::GetRelativePath($extracted,$file.FullName)
        $installed = Join-Path $payload $relative
        if (!(Test-Path -LiteralPath $installed -PathType Leaf) -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $installed).Hash) {
            throw "Installed payload differs from updater ZIP: $relative"
        }
    }
    Run-Checked (Join-Path $payload 'Desktop.exe') @('--verify-package') 30000
    try{Run-Checked (Join-Path $payload 'Desktop.exe') @('--verify-studio-layout') 45000}
    catch{ $layoutError=Join-Path ([IO.Path]::GetTempPath()) 'ss32-studio-layout-error.txt';if(Test-Path $layoutError){Get-Content -LiteralPath $layoutError;Remove-Item -LiteralPath $layoutError -Force};throw }
    # The optional SDK is not bundled; the previously tested native client is.
    foreach($name in @('browser-runtime','.playwright','Microsoft.Playwright.dll','playwright.ps1')){
        if(Test-Path -LiteralPath (Join-Path $payload $name)){throw "Obsolete browser component installed: $name"}
    }
    foreach($name in @('Sys32CefProbe.dll','base-sha256.txt','client-sha256.txt','Run-CEFProbe.ps1')){
        if(!(Test-Path -LiteralPath (Join-Path $payload ('cef-client/'+$name)))){throw "CEF client file missing: $name"}
    }
    $entry = Get-ItemProperty -LiteralPath $reg
    if ($entry.DisplayVersion -ne (Get-Content VERSION -Raw).Trim()) { throw 'Installed version registration is wrong.' }
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Stream-sys32.lnk'
    $shell = New-Object -ComObject WScript.Shell
    if (!(Test-Path -LiteralPath $shortcut) -or $shell.CreateShortcut($shortcut).TargetPath -ne (Join-Path $payload 'Desktop.exe')) { throw 'Start menu shortcut missing or invalid.' }
    # Simulate legacy browser payload from a prior release and verify the
    # installer removes only its owned files on repair/update.
    $legacy=Join-Path $payload 'browser-runtime/old-shell'
    New-Item -ItemType Directory -Path $legacy -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $legacy 'chrome-headless-shell.exe') -Value 'legacy fixture'
    Add-Content -LiteralPath (Join-Path $payload 'installer-owned-files.txt') -Value 'browser-runtime/old-shell/chrome-headless-shell.exe' -Encoding ascii
    $cached=Join-Path $data 'extensions/browser-source/cef-runtime/cef-sdk-158.0.6'
    New-Item -ItemType Directory -Path $cached -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $cached 'preserve-sdk.txt') -Value 'saved SDK'
    Run-Checked $setup @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-')
    if(Test-Path -LiteralPath (Join-Path $legacy 'chrome-headless-shell.exe')){throw 'Legacy owned browser was not removed'}
    if(!(Test-Path -LiteralPath (Join-Path $cached 'preserve-sdk.txt'))){throw 'Saved SDK was removed'}
    # Simulate a new file introduced by an in-app update after the setup was run.
    Set-Content -LiteralPath (Join-Path $payload 'future-update-owned.dll') -Value 'test'
    Add-Content -LiteralPath (Join-Path $payload 'installer-owned-files.txt') -Value 'future-update-owned.dll' -Encoding ascii
    Set-Content -LiteralPath (Join-Path $payload 'user-recording.txt') -Value 'unowned data'
    $uninstaller = @(Get-ChildItem -LiteralPath $install -Filter 'unins*.exe' -File)
    if ($uninstaller.Count -ne 1) { throw 'Expected exactly one uninstaller.' }
    $uninstallLog = Join-Path $work 'uninstall.log'
    Run-Checked $uninstaller[0].FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG="' + $uninstallLog + '"'))
    # Inno's original uninstaller launches a temporary copy and can return
    # before that worker finishes deleting files or removing registration.
    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (!(Test-Path -LiteralPath $reg) -and
            !(Test-Path -LiteralPath $uninstaller[0].FullName) -and
            !(Test-Path -LiteralPath (Join-Path $payload 'future-update-owned.dll')) -and
            !(Test-Path -LiteralPath $shortcut)) { break }
        Start-Sleep -Milliseconds 500
    }
    if (Test-Path -LiteralPath (Join-Path $payload 'future-update-owned.dll')) { throw 'Updated application-owned file was not removed.' }
    $remaining = @(Get-ChildItem -LiteralPath $payload -Recurse -File -Force)
    if ($remaining.Count -ne 1 -or $remaining[0].Name -ne 'user-recording.txt' -or (Get-Content -LiteralPath $remaining[0].FullName -Raw).Trim() -ne 'unowned data') { throw ('Uninstall removed an unowned file or left application binaries. Remaining: ' + (($remaining | ForEach-Object { [IO.Path]::GetRelativePath($payload,$_.FullName) }) -join ', ')) }
    Remove-Item -LiteralPath $remaining[0].FullName
    if ((Get-ChildItem -LiteralPath $payload -Force | Measure-Object).Count -eq 0) { Remove-Item -LiteralPath $payload }
    if (Test-Path -LiteralPath $reg) { throw 'Uninstall registration remains.' }
    if (Test-Path -LiteralPath $shortcut) { throw 'Start menu shortcut remains.' }
    if (!(Test-Path -LiteralPath $sentinel) -or (Get-Content -LiteralPath $sentinel -Raw).Trim() -ne 'user data') { throw 'Uninstall altered AppData.' }
    Write-Host 'Installer smoke passed: exact updater payload, launch validation, registration, shortcut, removal and AppData preservation.'
} catch {
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 80 }
    if ($uninstallLog -and (Test-Path -LiteralPath $uninstallLog)) { Get-Content -LiteralPath $uninstallLog -Tail 120 }
    throw
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    if (Test-Path -LiteralPath (Join-Path $data 'installer-smoke-preserve.txt')) { Remove-Item -LiteralPath (Join-Path $data 'installer-smoke-preserve.txt') -Force }
}
