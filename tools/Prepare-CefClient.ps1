param([Parameter(Mandatory)][string]$Payload)
$ErrorActionPreference='Stop'
# Only CI/build downloads the pinned base. The desktop installer ships the
# small renderer DLL and hashes, not another copy of Chromium.
$hash='4cb629f9709856fba5e4f290f17196ea3aa57bffa751c213a51f5a4e2e08845c'
$uri='https://github.com/Anshul-sys32/Stream-sys32/releases/download/cef-runtime-v0.2.1/SYS32-CEF-Runtime-windows-x64.zip'
$root=(Resolve-Path -LiteralPath $Payload).Path
$client=Join-Path $root 'cef-client'
if(Test-Path -LiteralPath $client){throw 'Expected a clean CEF client payload.'}
$work=Join-Path ([IO.Path]::GetTempPath()) ('ss32-cef-client-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $archive=Join-Path $work 'base.zip'
    Invoke-WebRequest -Uri $uri -OutFile $archive
    if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $hash){throw 'Pinned CEF base checksum mismatch'}
    $base=Join-Path $work 'base'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$base)
    New-Item -ItemType Directory -Path $client | Out-Null
    $built=Join-Path (Split-Path -Parent $PSScriptRoot) 'build/verified-cef-client'
    if('result=rendered' -notin (Get-Content -LiteralPath (Join-Path $built 'FIXTURE-RESULT.txt')) -or 'live=rendered' -notin (Get-Content -LiteralPath (Join-Path $built 'LIVE-RESULT.txt'))){throw 'CEF client validation missing'}
    Copy-Item -LiteralPath (Join-Path $built 'Sys32CefProbe.dll') -Destination $client
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) 'experiments/cef-browser/Run-CEFProbe.ps1') -Destination $client
    $dll=Join-Path $client 'Sys32CefProbe.dll'
    if((Get-Item -LiteralPath $dll).Length -gt 8MB){throw 'CEF client unexpectedly large'}
    (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash | Set-Content -LiteralPath (Join-Path $client 'client-sha256.txt') -Encoding ascii
    $ignore=@('Sys32CefProbe.dll','BUILD-INFO.txt','FIXTURE-RESULT.txt','LIVE-RESULT.txt','README.md','Run-CEFProbe.ps1','debug.log')
    $manifest=@(Get-ChildItem -LiteralPath $base -Recurse -File | Where-Object {$_.Name -notin $ignore} | ForEach-Object {
        $relative=[IO.Path]::GetRelativePath($base,$_.FullName).Replace('\','/')
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash+'  '+$relative
    } | Sort-Object)
    if($manifest.Count -lt 5){throw 'CEF base manifest incomplete'}
    $manifest | Set-Content -LiteralPath (Join-Path $client 'base-sha256.txt') -Encoding ascii
    # Exercise offline migration using the actual previous release, not merely
    # a synthetic marker. Both SDKs must match the same base manifest.
    $testRoot=Join-Path $work 'test-runtime'
    New-Item -ItemType Directory -Path $testRoot | Out-Null
    $old=Join-Path $testRoot 'cef-runtime-v0.2.0'
    $oldArchive=Join-Path $work 'old.zip'
    Invoke-WebRequest -Uri 'https://github.com/Anshul-sys32/Stream-sys32/releases/download/cef-runtime-v0.2.0/SYS32-CEF-Runtime-windows-x64.zip' -OutFile $oldArchive
    if((Get-FileHash -LiteralPath $oldArchive -Algorithm SHA256).Hash -ne 'f64e22f60084a73381699cdbfb4a16f353cfb8bd8144812ebeea627e10bd59ac'){throw 'Old CEF archive checksum mismatch'}
    [IO.Compression.ZipFile]::ExtractToDirectory($oldArchive,$old)
    @('cef-runtime-v0.2.0','f64e22f60084a73381699cdbfb4a16f353cfb8bd8144812ebeea627e10bd59ac') | Set-Content -LiteralPath (Join-Path $old 'verified-install') -Encoding ascii
    $p=Start-Process -FilePath (Join-Path $root 'Desktop.exe') -ArgumentList @('--verify-cef-reuse',('"'+$testRoot+'"')) -PassThru
    try{if(!$p.WaitForExit(60000)){$p.Kill();throw 'Offline reuse test timeout'};if($p.ExitCode -ne 0){throw 'Offline reuse test failed'}}finally{$p.Dispose()}
    $saved=Join-Path $testRoot 'cef-sdk-158.0.6'
    if((Test-Path -LiteralPath $old) -or !(Test-Path -LiteralPath (Join-Path $saved 'libcef.dll')) -or (Get-FileHash -LiteralPath (Join-Path $saved 'Sys32CefProbe.dll')).Hash -ne (Get-FileHash -LiteralPath $dll).Hash){throw 'CEF migration did not preserve and update the runtime'}
    Write-Host "Offline CEF reuse verified. Client payload: $((Get-Item -LiteralPath $dll).Length) bytes plus checksums."
} finally {Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue}
