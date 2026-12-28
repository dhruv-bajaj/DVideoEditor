param([string]$AppFolder="out/R8",[string]$FixtureFolder="out/r8test",[switch]$VisualOnly,[switch]$R9)
$ErrorActionPreference="Stop"
$bin=(Resolve-Path $AppFolder).Path
$editorPath=if(Test-Path "$bin/DVideoEditor.exe"){"$bin/DVideoEditor.exe"}else{"$bin/Luma.exe"}
$folder=(New-Item -ItemType Directory -Path $FixtureFolder -Force).FullName
function Invoke-VisualTool([string[]]$Arguments){
    & "$bin/ffmpeg.exe" -v error -y @Arguments
    if($LASTEXITCODE){throw "FFmpeg failed"}
}
Invoke-VisualTool @("-f","lavfi","-i","testsrc2=size=640x360:rate=30","-f","lavfi","-i","sine=frequency=440","-t","2","-c:v","libx264","-c:a","aac","$folder/camera.mp4")
Invoke-VisualTool @("-f","lavfi","-i","color=c=red:s=96x96:r=10:d=0.5","-f","lavfi","-i","color=c=blue:s=96x96:r=10:d=0.5","-filter_complex","[0:v][1:v]concat=n=2:v=1:a=0","$folder/motion.gif")
$mode="--r8-test"
if($R9){
    $mode="--r9-test"
    Invoke-VisualTool @("-f","lavfi","-i","color=red:s=320x180:r=30:d=1","-f","lavfi","-i","color=blue:s=320x180:r=30:d=1","-filter_complex","[0:v][1:v]concat=n=2:v=1:a=0","-c:v","libx264","-g","90","$folder/trim.mp4")
    Invoke-VisualTool @("-f","lavfi","-i","color=c=red:s=400x400","-frames:v","1","$folder/sample.png")
}
$process=Start-Process -FilePath $editorPath -WorkingDirectory $bin -ArgumentList $mode,('"'+$folder+'"') -WindowStyle Hidden -PassThru
if(!$process.WaitForExit(180000)){$process.Kill();throw "Visual test timed out"}
Get-Content "$folder/visuals.log"
if($process.ExitCode -or !(Select-String -Path "$folder/visuals.log" -SimpleMatch "PASS webcam audio export" -Quiet)){throw "R8 checks incomplete"}
Invoke-VisualTool @("-ss","0.5","-i","$folder/webcam.mp4","-frames:v","1","$folder/webcam.png")
Invoke-VisualTool @("-i","$folder/webcam.mp4","-ac","1","-ar","8000","-f","s16le","$folder/webcam.pcm")
$audio=[IO.File]::ReadAllBytes("$folder/webcam.pcm")
if($audio.Length -lt 30000 -or !($audio | Where-Object {$_ -gt 0} | Select-Object -First 1)){throw "Missing webcam audio"}
foreach($time in "0.2","0.9","1.2","1.8"){
    Invoke-VisualTool @("-ss",$time,"-i","$folder/visuals.mp4","-frames:v","1","$folder/frame-$time.png")
    Invoke-VisualTool @("-ss",$time,"-i","$folder/visuals.mp4","-frames:v","1","-pix_fmt","rgb24","-f","rawvideo","$folder/frame.rgb")
    $pixels=[IO.File]::ReadAllBytes("$folder/frame.rgb")
    $corner=(70*640+130)*3
    $center=(180*640+240)*3
    $gif=(120*640+510)*3
    if([Math]::Abs($pixels[$corner]-18) -gt 10 -or [Math]::Abs($pixels[$corner+2]-86) -gt 10){throw "Circle corner at $time"}
    if([Math]::Abs($pixels[$center]-$pixels[$center+2]) -gt 12){throw "Monochrome center at $time"}
    $channel=if($time -in "0.2","1.2"){0}else{2}
    if($pixels[$gif+$channel] -lt 180){throw "GIF phase at $time"}
}
Write-Host "PASS circle mask, color grade and animated GIF across cuts"
if(!$VisualOnly){& "$PSScriptRoot/Test-R7.ps1" -AppFolder $bin -FixtureFolder $folder}
