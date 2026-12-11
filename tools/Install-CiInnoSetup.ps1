$ErrorActionPreference = 'Stop'
$iscc = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe'
$usable = $false
if (Test-Path -LiteralPath $iscc) {
    $v = [Diagnostics.FileVersionInfo]::GetVersionInfo($iscc)
    $usable = $v.FileMajorPart -eq 6 -and ([version]::new($v.FileMajorPart,$v.FileMinorPart,$v.FileBuildPart) -ge [version]'6.5.4')
}
if (!$usable) {
    choco upgrade innosetup --version=6.7.1 --yes --no-progress --limit-output
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup installation failed.' }
}
if (!(Test-Path -LiteralPath $iscc)) { throw 'Inno Setup compiler was not found.' }
Write-Host "Using Inno Setup compiler: $iscc"
