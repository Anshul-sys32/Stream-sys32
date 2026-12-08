$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'MSVC x64 build tools are required.' }
$dev = Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Include'
$cppwinrt = Get-ChildItem $sdk -Directory | Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'cppwinrt' } | Where-Object { Test-Path (Join-Path $_ 'winrt\Windows.Graphics.Capture.h') } | Select-Object -First 1
if (-not $cppwinrt) { throw 'Windows SDK C++/WinRT headers are required.' }
$out = Join-Path $root 'src\Desktop\obj\native'
New-Item -ItemType Directory -Force $out | Out-Null
$src = Join-Path $root 'src\NativeWindowCapture\WindowCapture.cpp'
Push-Location $out
try {
    $command = 'call "' + $dev + '" -arch=x64 -host_arch=x64 && cl /nologo /std:c++20 /Zc:__cplusplus /EHsc /O2 /MT /LD /I"' + $cppwinrt + '" "' + $src + '" /link /OUT:StreamSys32.WindowCapture.dll d3d11.lib d2d1.lib dxgi.lib windowsapp.lib user32.lib'
    & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path 'StreamSys32.WindowCapture.dll')) { throw 'Native GPU capture build failed.' }
    $dll = [System.Runtime.InteropServices.NativeLibrary]::Load((Join-Path $out 'StreamSys32.WindowCapture.dll'))
    try {
        foreach ($name in @('ss32_gpu_probe','ss32_gpu_request_borderless','ss32_gpu_open_borderless','ss32_gpu_open','ss32_gpu_read','ss32_gpu_last_error','ss32_gpu_last_stage','ss32_gpu_close')) { $null = [System.Runtime.InteropServices.NativeLibrary]::GetExport($dll,$name) }
    } finally { [System.Runtime.InteropServices.NativeLibrary]::Free($dll) }
} finally { Pop-Location }
