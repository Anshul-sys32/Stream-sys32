param([Parameter(Mandatory)][string]$Runtime)
$ErrorActionPreference='Stop'
$work=Join-Path $env:RUNNER_TEMP ('cef-cooldown-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$portFile=Join-Path $work 'port.txt'
$server=Start-Process -FilePath (Get-Command python).Source -ArgumentList @('"'+(Join-Path $PSScriptRoot 'web_fixture.py')+'"','"'+$portFile+'"') -PassThru
function Read-Shared([string]$path){
    $f=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try{$r=[IO.StreamReader]::new($f);try{return $r.ReadToEnd()}finally{$r.Dispose()}}finally{$f.Dispose()}
}
function Launch([string]$path,[string]$mode,[bool]$live){
    $dir=Join-Path $work ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dir | Out-Null
    [IO.File]::WriteAllText((Join-Path $dir 'url.txt'),"http://127.0.0.1:$port/$path",[Text.UTF8Encoding]::new($false))
    $argsList=@('--overlay-probe');if($live){$argsList+= '--live'}
    $p=Start-Process -FilePath (Join-Path $Runtime 'Sys32CefProbe.exe') -ArgumentList $argsList -WorkingDirectory $Runtime -Environment @{
        SYS32_CEF_PROBE_WORKSPACE=$dir;SYS32_CEF_PROFILE=(Join-Path $dir 'profile');SYS32_CEF_MODE=$mode;
        SYS32_CEF_COOLDOWNS=(Join-Path $work 'cooldowns');SYS32_CEF_PARENT=[string]$PID;
        SYS32_CEF_WIDTH='320';SYS32_CEF_HEIGHT='180';SYS32_CEF_FPS='5'
    } -PassThru
    return @{Process=$p;Directory=$dir}
}
function Cleanup($run){
    if(!$run.Process.HasExited){$run.Process.Kill($true);$run.Process.WaitForExit()}
    $run.Process.Dispose()
}
try{
    $deadline=[DateTime]::UtcNow.AddSeconds(10)
    while(!(Test-Path -LiteralPath $portFile) -and [DateTime]::UtcNow -lt $deadline -and !$server.HasExited){Start-Sleep -Milliseconds 100}
    $port=[int](Get-Content -LiteralPath $portFile -Raw)
    $run=Launch 'animated' 'compatibility' $true
    try{
        $colors=[Collections.Generic.HashSet[string]]::new()
        $deadline=[DateTime]::UtcNow.AddSeconds(30)
        while([DateTime]::UtcNow -lt $deadline -and !$run.Process.HasExited -and $colors.Count -lt 2){
            try{
                $f=[IO.File]::Open((Join-Path $run.Directory 'live-frame.bgra'),[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
                try{
                    if($f.Length -eq 320*180*4){
                        $pixel=[byte[]]::new(4);$f.Position=(10*320+10)*4;$f.ReadExactly($pixel)
                        $clear=[byte[]]::new(4);$f.Position=(100*320+100)*4;$f.ReadExactly($clear)
                        if($pixel[3] -eq 255 -and $clear[3] -eq 0){
                            if($pixel[0] -gt 245 -and $pixel[1] -lt 10 -and $pixel[2] -lt 10){[void]$colors.Add('blue')}
                            if($pixel[0] -lt 10 -and $pixel[1] -gt 245 -and $pixel[2] -gt 245){[void]$colors.Add('yellow')}
                        }
                    }
                }finally{$f.Dispose()}
            }catch [IO.IOException]{}
            Start-Sleep -Milliseconds 100
        }
        if($colors.Count -ne 2){throw 'Independent animated overlay did not render both colors with transparency'}
        New-Item -ItemType File -Path (Join-Path $run.Directory 'stop') | Out-Null
        if(!$run.Process.WaitForExit(15000) -or $run.Process.ExitCode -ne 0){throw 'Animated overlay shutdown failed'}
    }finally{Cleanup $run}
    $before=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $run=Launch 'limited' 'compatibility' $true
    try{
        if(!$run.Process.WaitForExit(60000)){throw '429 renderer did not stop'}
        $state=Read-Shared (Join-Path $run.Directory 'live-state.txt')
        if($state -notmatch '^rate-limited;until=([0-9]+)$'){throw "Expected rate-limit state, got $state"}
        $until=[long]$Matches[1]
        if($until -lt $before+120 -or $until -gt [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+120){throw 'Retry-After not respected'}
        $requests=Join-Path $work 'requests.txt'
        $count=@(Get-Content -LiteralPath $requests).Count
        if($count -ne 1){throw 'Unexpected repeated rate-limited requests'}
    }finally{Cleanup $run}
    foreach($live in @($true,$false)){
        $run=Launch 'limited' 'restricted' $live
        try{
            if(!$run.Process.WaitForExit(10000) -or $run.Process.ExitCode -ne 18){throw 'Cooldown did not block new renderer'}
            if((Read-Shared (Join-Path $run.Directory 'live-state.txt')) -ne "rate-limited;until=$until"){throw 'Cooldown deadline changed'}
            if(@(Get-Content -LiteralPath $requests).Count -ne $count -or @(Get-Content -LiteralPath (Join-Path $work 'navigation.txt')).Count -ne 1){throw 'Network request sent during cooldown'}
            if(Test-Path -LiteralPath (Join-Path $run.Directory 'profile')){throw 'CEF initialized during cooldown'}
        }finally{Cleanup $run}
    }
    Write-Host 'CEF independent animated overlay and persistent HTTP 429 cooldown tests passed.'
}finally{if(!$server.HasExited){$server.Kill($true);$server.WaitForExit()};$server.Dispose();Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue}
