param([string]$AppFolder="out/R9",[string]$FixtureFolder="out/r9test",[switch]$VisualOnly)
$ErrorActionPreference="Stop"
& "$PSScriptRoot/Test-R8.ps1" -AppFolder $AppFolder -FixtureFolder $FixtureFolder -VisualOnly:$VisualOnly -R9
$folder=(Resolve-Path $FixtureFolder).Path
$bin=(Resolve-Path $AppFolder).Path
if(!(Select-String -Path "$folder/visuals.log" -SimpleMatch "PASS all sticker motion exports" -Quiet)){throw "R9 suite incomplete"}
& "$bin/ffmpeg.exe" -v error -y -ss 0.5 -i "$folder/heart.mp4" -frames:v 1 "$folder/heart.png"
if($LASTEXITCODE){throw "Heart frame missing"}
& "$bin/ffmpeg.exe" -v error -y -i "$folder/moves.mp4" -vf "fps=4,scale=180:-1,tile=4x8" -frames:v 1 "$folder/moves.png"
if($LASTEXITCODE){throw "Motion export missing"}
# Red exists only in the discarded second. Check every frame, including the dissolve.
& "$bin/ffmpeg.exe" -v error -y -i "$folder/retained.mp4" -vf "scale=1:1" -pix_fmt rgb24 -f rawvideo "$folder/trim.rgb"
if($LASTEXITCODE){throw "Cannot read trimmed export"}
$rgb=[IO.File]::ReadAllBytes("$folder/trim.rgb")
if($rgb.Length -ne 180){throw "Unexpected trimmed export duration"}
for($i=0;$i -lt 60;$i++){
    if($rgb[3*$i] -gt 30 -or ($i -ge 27 -and $rgb[3*$i+2] -lt 100)){throw "Incorrect trim at frame $i"}
}
Write-Host "PASS all 60 frames honor trim across transition"
# Sample the two scale-based effects halfway through, so a frozen initial scale fails.
foreach($at in "0.5","7.5"){
    & "$bin/ffmpeg.exe" -v error -y -ss $at -i "$folder/moves.mp4" -frames:v 1 -pix_fmt gray -f rawvideo "$folder/motion.gray"
    if($LASTEXITCODE){throw "Cannot inspect motion at $at"}
    $pixels=[IO.File]::ReadAllBytes("$folder/motion.gray")
    $lit=0
    foreach($pixel in $pixels){if($pixel -gt 100){$lit++}}
    if($lit -lt 4000){throw "Scale failed at $at"}
}
Write-Host "PASS Pop and Flip return to full size"
