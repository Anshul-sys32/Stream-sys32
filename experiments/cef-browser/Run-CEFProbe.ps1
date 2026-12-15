param([switch]$Tracker)
$ErrorActionPreference = 'Stop'
$runtime = $PSScriptRoot
$exe = Join-Path $runtime 'Sys32CefProbe.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Extract the complete CEF probe artifact before running.' }
# The CEF SDK requires read/execute access for low-privilege AppContainer children.
# Only this extracted runtime directory is affected, never a user profile or parent.
& icacls.exe $runtime /grant '*S-1-15-2-2:(OI)(CI)(RX)' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not set CEF sandbox runtime ACL.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('SYS32-CEF-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$urlFile = Join-Path $work 'url.txt'
try {
    if ($Tracker) {
        $url = Read-Host 'Paste the official Tracker.gg Streaming Software URL (not Editor URL)'
        if ($url.Length -gt 2048 -or !$url.StartsWith('https://tracker.gg/overlays/overlay/')) { throw 'Expected the official streaming overlay URL.' }
        [IO.File]::WriteAllText($urlFile,$url,[Text.UTF8Encoding]::new($false))
        $url = $null
    }
    $argsList = if ($Tracker) { @('--tracker-probe') } else { @('--fixture') }
    $p = Start-Process -FilePath $exe -ArgumentList $argsList -WorkingDirectory $work -Environment @{SYS32_CEF_PROBE_WORKSPACE=$work} -PassThru
    try {
        if (!$p.WaitForExit(60000)) { $p.Kill($true); throw 'CEF probe timed out.' }
        $result = $p.ExitCode
    } finally { $p.Dispose() }
    $status = Join-Path $work 'status.txt'
    if (Test-Path -LiteralPath $status) { Get-Content -LiteralPath $status }
    if ($result -eq 0) {
        $frame = Join-Path $work 'frame.bgra'
        if (!(Test-Path -LiteralPath $status -PathType Leaf) -or !(Test-Path -LiteralPath $frame -PathType Leaf) -or (Get-Item -LiteralPath $frame).Length -ne 230400 -or 'result=rendered' -notin (Get-Content -LiteralPath $status) -or !(Test-Path -LiteralPath (Join-Path $work 'preview.bmp') -PathType Leaf)) { throw 'CEF returned success without valid output.' }
        Write-Host "Preview: $(Join-Path $work 'preview.bmp')"
    }
    elseif ($result -eq 15) { Write-Warning 'Provider denied or rate-limited access. No automatic retries or bypass.' }
    else {
        Write-Warning "Probe failed with exit code $result; HTTP success alone is not proof of visible content."
        if (Test-Path -LiteralPath (Join-Path $work 'preview.bmp') -PathType Leaf) { Write-Host "Diagnostic preview: $(Join-Path $work 'preview.bmp')" }
    }
    Write-Host "Diagnostic directory: $work"
    exit $result
} finally {
    Remove-Item -LiteralPath $urlFile -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $work 'profile') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $work 'cef.log') -Force -ErrorAction SilentlyContinue
}
