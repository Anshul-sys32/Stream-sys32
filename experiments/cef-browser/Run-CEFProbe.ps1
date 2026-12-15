param(
    [switch]$Tracker,
    [switch]$Overlay,
    [ValidateSet('Compatibility','Restricted')][string]$Mode='Compatibility',
    [ValidateRange(64,1920)][int]$Width=800,
    [ValidateRange(64,1920)][int]$Height=200,
    [ValidateRange(1,5)][int]$Fps=1,
    [switch]$FreshProfile
)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion -lt [version]'7.4'){throw 'Use PowerShell 7.4 or newer.'}
if($Tracker -and $Overlay){throw 'Choose Tracker or Overlay, not both.'}
$client=$PSScriptRoot
$root=Join-Path $env:LOCALAPPDATA 'Stream-sys32/extensions/browser-source'
$runtime=Join-Path $root 'cef-runtime/cef-sdk-158.0.6'
$exe=Join-Path $runtime 'Sys32CefProbe.exe'
$hash=(Get-Content -LiteralPath (Join-Path $client 'client-sha256.txt') -Raw).Trim()
if(!(Test-Path -LiteralPath $exe -PathType Leaf) -or (Get-FileHash -LiteralPath (Join-Path $runtime 'Sys32CefProbe.dll')).Hash -ne $hash){
    throw 'Open Browser Source settings and reuse/update the saved CEF SDK first. Run this script from the current desktop cef-client directory.'
}
if(!$Tracker -and !$Overlay){$Width=320;$Height=180;$Fps=5}
elseif($Overlay -and !$PSBoundParameters.ContainsKey('Height')){$Height=450}
if($Width*$Height -gt 1920*1080){throw 'Viewport exceeds the desktop browser-source budget.'}
$work=Join-Path ([IO.Path]::GetTempPath()) ('SYS32-CEF-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$gate=$null;$lease=$null
try {
    $profile=Join-Path $work 'profile'
    $argsList=@('--fixture')
    if($Tracker -or $Overlay){
        $url=Read-Host 'Paste the trusted streaming overlay URL'
        $uri=$null
        if($url.Length -gt 2048 -or ![Uri]::TryCreate($url,[UriKind]::Absolute,[ref]$uri) -or $uri.UserInfo -or ($uri.Scheme -ne 'https' -and !($uri.IsLoopback -and $uri.Scheme -eq 'http'))){throw 'Expected a trusted HTTPS or explicit loopback overlay.'}
        if($Tracker -and ($uri.Host -notin @('tracker.gg','www.tracker.gg') -or !$uri.AbsolutePath.StartsWith('/overlays/overlay/'))){throw 'Expected the official Tracker streaming overlay URL.'}
        [IO.File]::WriteAllText((Join-Path $work 'url.txt'),$url,[Text.UTF8Encoding]::new($false))
        $argsList=if($Tracker){@('--tracker-probe')}else{@('--overlay-probe')}
        if(!$FreshProfile){
            $profiles=Join-Path $root 'cef-profiles'
            New-Item -ItemType Directory -Path $profiles -Force | Out-Null
            $gate=[IO.File]::Open((Join-Path $profiles 'storage.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite)
            $key=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($url+"`n"+$Width+"`n"+$Height+"`n"+$Fps+"`n"+$Mode))))
            $lease=[IO.File]::Open((Join-Path $profiles ($key+'.lock')),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
            $profile=Join-Path $profiles $key
        }
        $url=$null
    }
    $p=Start-Process -FilePath $exe -ArgumentList $argsList -WorkingDirectory $runtime -Environment @{
        SYS32_CEF_PROBE_WORKSPACE=$work;SYS32_CEF_MODE=$Mode.ToLowerInvariant();SYS32_CEF_PROFILE=$profile;
        SYS32_CEF_COOLDOWNS=(Join-Path $root 'cef-cooldowns');
        SYS32_CEF_WIDTH=[string]$Width;SYS32_CEF_HEIGHT=[string]$Height;SYS32_CEF_FPS=[string]$Fps
    } -PassThru
    try {
        if(!$p.WaitForExit(65000)){$p.Kill($true);$p.WaitForExit();throw 'CEF diagnostic timed out.'}
        $result=$p.ExitCode
    } finally {$p.Dispose()}
    $status=Join-Path $work 'status.txt'
    if(Test-Path -LiteralPath $status){Get-Content -LiteralPath $status}
    $frame=Join-Path $work 'frame.bgra'
    if($result -eq 0 -and (!(Test-Path -LiteralPath $status) -or !(Test-Path -LiteralPath $frame) -or (Get-Item -LiteralPath $frame).Length -ne $Width*$Height*4 -or 'result=rendered' -notin (Get-Content -LiteralPath $status))){throw 'CEF did not produce a valid frame.'}
    if(Test-Path -LiteralPath (Join-Path $work 'preview.bmp')){Write-Host "Preview: $(Join-Path $work 'preview.bmp')"}
    if($result -ne 0){Write-Warning "Diagnostic exit $result. Provider denial is not retried or bypassed."}
    Write-Host "Diagnostic directory: $work"
    exit $result
} finally {
    if($lease){$lease.Dispose()};if($gate){$gate.Dispose()}
    Remove-Item -LiteralPath (Join-Path $work 'url.txt') -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $work 'profile') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $work 'cef.log') -Force -ErrorAction SilentlyContinue
}
