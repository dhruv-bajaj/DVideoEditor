# Compile the self-contained publish folder using Inno Setup 6.7.4 or newer.
[CmdletBinding()]
param(
    [string]$AppFolder = "$PSScriptRoot/../out/R10.3",
    [string]$OutputFolder = "$PSScriptRoot/../out",
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '10.3.0',
    [string]$IconPath = "$PSScriptRoot/../DVideoEditor.ico",
    [string]$Compiler
)
$ErrorActionPreference = 'Stop'
if (!$Compiler) {
    $candidates = @(
        "$PSScriptRoot/../out/inno6/ISCC.exe"
        "${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe"
        "$env:ProgramFiles/Inno Setup 6/ISCC.exe"
        "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe"
        (Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue).Source
    )
    $Compiler = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$Compiler) { throw 'Install Inno Setup 6.7.4 or provide -Compiler with the path to ISCC.exe.' }
$Compiler = (Resolve-Path -LiteralPath $Compiler).Path
$payload = (Resolve-Path -LiteralPath $AppFolder).Path
$icon = (Resolve-Path -LiteralPath $IconPath).Path
$destination = (New-Item -ItemType Directory -Path $OutputFolder -Force).FullName
if (($destination + '\').StartsWith($payload + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The installer output folder must be outside the published application folder.'
}
foreach ($name in 'DVideoEditor.exe','DVideoEditor.Update.exe','ffmpeg.exe','ffprobe.exe','FFmpeg-LICENSE.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $payload $name) -PathType Leaf)) {
        throw "Missing $name in $payload. Publish the application and add the media tools first."
    }
}
& $Compiler '/Qp' "/DAppVersion=$Version" "/DPayloadPath=$payload" "/DOutputPath=$destination" "/DIconPath=$icon" "$PSScriptRoot/DVideoEditor.iss"
if ($LASTEXITCODE) { throw "Inno Setup failed with exit code $LASTEXITCODE." }
Get-Item -LiteralPath (Join-Path $destination 'DVideoEditor-Setup.exe')
