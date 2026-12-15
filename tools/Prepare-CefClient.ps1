param([Parameter(Mandatory)][string]$Payload)
$ErrorActionPreference='Stop'
# CI supplies the tested client and exact pinned SDK from this workflow.
# Never download superseded experimental release packages.
$root=(Resolve-Path -LiteralPath $Payload).Path
$client=Join-Path $root 'cef-client'
if(Test-Path -LiteralPath $client){throw 'Expected a clean CEF client payload.'}
$repo=Split-Path -Parent $PSScriptRoot
$built=Join-Path $repo 'build/verified-cef-client'
$sdk=Join-Path $repo 'build/verified-cef-sdk'
if('result=rendered' -notin (Get-Content -LiteralPath (Join-Path $built 'FIXTURE-RESULT.txt')) -or 'live=rendered' -notin (Get-Content -LiteralPath (Join-Path $built 'LIVE-RESULT.txt'))){throw 'CEF client validation missing'}
$archive=Join-Path $sdk 'SYS32-CEF-SDK-windows-x64.zip'
$checksum=(Get-Content -LiteralPath (Join-Path $sdk 'CEF-SDK-SHA256SUMS.txt') -Raw).Trim()
if($checksum -notmatch '^([A-Fa-f0-9]{64})  SYS32-CEF-SDK-windows-x64\.zip$'){throw 'Invalid SDK checksum'}
if((Get-FileHash -LiteralPath $archive).Hash -ne $Matches[1]){throw 'SDK checksum mismatch'}
if((Get-FileHash -LiteralPath (Join-Path $sdk 'base-sha256.txt')).Hash -ne (Get-FileHash -LiteralPath (Join-Path $built 'base-sha256.txt')).Hash){throw 'SDK manifest mismatch'}
New-Item -ItemType Directory -Path $client | Out-Null
Copy-Item -LiteralPath (Join-Path $built 'Sys32CefProbe.dll') -Destination $client
Copy-Item -LiteralPath (Join-Path $built 'base-sha256.txt') -Destination $client
Copy-Item -LiteralPath (Join-Path $repo 'experiments/cef-browser/Run-CEFProbe.ps1') -Destination $client
$dll=Join-Path $client 'Sys32CefProbe.dll'
if((Get-Item -LiteralPath $dll).Length -gt 8MB){throw 'CEF client unexpectedly large'}
(Get-FileHash -LiteralPath $dll).Hash | Set-Content -LiteralPath (Join-Path $client 'client-sha256.txt') -Encoding ascii
$work=Join-Path ([IO.Path]::GetTempPath()) ('ss32-cef-client-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try{
    # Actual SDK files, synthetic legacy marker and old renderer. The previous
    # release archives are gone, so this tests migration without depending on them.
    $old=Join-Path $work 'cef-runtime-v0.2.0'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$old)
    @('cef-runtime-v0.2.0','f64e22f60084a73381699cdbfb4a16f353cfb8bd8144812ebeea627e10bd59ac') | Set-Content -LiteralPath (Join-Path $old 'verified-install') -Encoding ascii
    [IO.File]::WriteAllText((Join-Path $old 'Sys32CefProbe.dll'),'legacy renderer fixture')
    $p=Start-Process -FilePath (Join-Path $root 'Desktop.exe') -ArgumentList @('--verify-cef-reuse',('"'+$work+'"')) -PassThru
    try{if(!$p.WaitForExit(60000)){$p.Kill();throw 'Offline reuse test timeout'};if($p.ExitCode -ne 0){throw 'Offline reuse test failed'}}finally{$p.Dispose()}
    $saved=Join-Path $work 'cef-sdk-158.0.6'
    if((Test-Path -LiteralPath $old) -or !(Test-Path -LiteralPath (Join-Path $saved 'libcef.dll')) -or (Get-FileHash -LiteralPath (Join-Path $saved 'Sys32CefProbe.dll')).Hash -ne (Get-FileHash -LiteralPath $dll).Hash){throw 'CEF migration failed'}
    Write-Host "Offline CEF migration passed. Renderer client: $((Get-Item -LiteralPath $dll).Length) bytes."
}finally{Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue}
