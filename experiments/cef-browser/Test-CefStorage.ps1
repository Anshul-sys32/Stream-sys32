param([Parameter(Mandatory)][string]$Runtime)
$ErrorActionPreference='Stop'
$work=Join-Path $env:RUNNER_TEMP ('cef-storage-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$portFile=Join-Path $work 'port.txt'
$server=Start-Process -FilePath (Get-Command python).Source -ArgumentList @('"'+(Join-Path $PSScriptRoot 'web_fixture.py')+'"','"'+$portFile+'"') -PassThru
function Read-Shared([string]$path){
    $file=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try{$reader=[IO.StreamReader]::new($file);try{return $reader.ReadToEnd()}finally{$reader.Dispose()}}finally{$file.Dispose()}
}
function Check-Session([string]$mode,[string]$profile,[int]$color,[bool]$expectBlocked){
    $dir=Join-Path $work ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dir | Out-Null
    [IO.File]::WriteAllText((Join-Path $dir 'url.txt'),"http://127.0.0.1:$port/",[Text.UTF8Encoding]::new($false))
    $p=Start-Process -FilePath (Join-Path $Runtime 'Sys32CefProbe.exe') -ArgumentList @('--overlay-probe','--live') -WorkingDirectory $Runtime -Environment @{
        SYS32_CEF_PROBE_WORKSPACE=$dir;SYS32_CEF_PROFILE=$profile;SYS32_CEF_MODE=$mode;
        SYS32_CEF_COOLDOWNS=(Join-Path $work 'cooldowns');
        SYS32_CEF_PARENT=[string]$PID;SYS32_CEF_WIDTH='320';SYS32_CEF_HEIGHT='180';SYS32_CEF_FPS='5'
    } -PassThru
    try{
        $deadline=[DateTime]::UtcNow.AddSeconds(35);$ok=$false
        $frame=Join-Path $dir 'live-frame.bgra';$diagnostic=Join-Path $dir 'live-diagnostics.txt'
        $pixel=(10*320+10)*4
        while([DateTime]::UtcNow -lt $deadline -and !$p.HasExited){
            try{
                if($expectBlocked){
                    if((Read-Shared $diagnostic) -match 'blocked_method=POST 127\.0\.0\.1 count=[1-9]'){$ok=$true;break}
                }else{
                    $stream=[IO.File]::Open($frame,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
                    try{
                        if($stream.Length -eq 320*180*4){
                            $stream.Position=$pixel;$data=[byte[]]::new(4);$stream.ReadExactly($data)
                            if($data[$color] -gt 245 -and $data[3] -gt 245 -and $data[(3-$color)] -lt 10){$ok=$true;break}
                        }
                    }finally{$stream.Dispose()}
                }
            }catch [IO.IOException]{}
            Start-Sleep -Milliseconds 200
        }
        if(!$ok){if(Test-Path $diagnostic){Get-Content -LiteralPath $diagnostic};throw "CEF web fixture failed: $mode color=$color blocked=$expectBlocked"}
        Start-Sleep -Seconds 2
        New-Item -ItemType File -Path (Join-Path $dir 'stop') | Out-Null
        if(!$p.WaitForExit(15000) -or $p.ExitCode -ne 0){throw 'CEF web fixture shutdown failed'}
    }finally{if(!$p.HasExited){$p.Kill($true);$p.WaitForExit()};$p.Dispose()}
}
try{
    $deadline=[DateTime]::UtcNow.AddSeconds(10)
    while(!(Test-Path -LiteralPath $portFile) -and [DateTime]::UtcNow -lt $deadline -and !$server.HasExited){Start-Sleep -Milliseconds 100}
    $port=[int](Get-Content -LiteralPath $portFile -Raw)
    $profile=Join-Path $work 'persistent-profile'
    Check-Session 'compatibility' $profile 2 $false
    Check-Session 'compatibility' $profile 1 $false
    Check-Session 'restricted' (Join-Path $work 'restricted-profile') 2 $true
    Write-Host 'CEF web fixture passed: POST allowed in compatibility, blocked in restricted, localStorage preserved across restarts.'
}finally{if(!$server.HasExited){$server.Kill($true);$server.WaitForExit()};$server.Dispose();Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue}
