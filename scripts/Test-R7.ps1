# Run from the project root with a published, self-contained R7 package.
param([string]$AppFolder = "out/R7", [string]$FixtureFolder = "out/r7test", [switch]$LongRender)
$ErrorActionPreference = "Stop"
$bin=(Resolve-Path $AppFolder).Path
$editorPath=if(Test-Path "$bin/DVideoEditor.exe"){"$bin/DVideoEditor.exe"}else{"$bin/Luma.exe"}
$folder = (New-Item -ItemType Directory -Path $FixtureFolder -Force).FullName

function Invoke-LumaTool([string]$Command, [string[]]$Arguments) {
    & (Join-Path $bin $Command) @Arguments
    if ($LASTEXITCODE) { throw "$Command exited with $LASTEXITCODE" }
}
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","testsrc2=s=640x360:r=30","-f","lavfi","-i","sine=frequency=440","-t","2","-c:v","libx264","-c:a","aac","$folder/clip.mp4")
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","color=s=480x640:c=red","-frames:v","1","$folder/still.png")
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","sine=frequency=310","-t","1","$folder/audio.wav")

Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-i","$folder/still.png","-frames:v","1","$folder/photo.jpg")
foreach($ext in "mp3","m4a"){
    $hz=if($ext -eq "mp3"){620}else{930}
    Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","sine=frequency=$hz","-t","1","$folder/voice.$ext")
}
function Invoke-LumaSmoke([string]$Mode, [string]$InputPath) {
    $process = Start-Process -FilePath $editorPath -WorkingDirectory $bin -ArgumentList $Mode,('"' + $InputPath + '"') -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(480000)) { $process.Kill(); throw "Timeout in $Mode" }
    if ($process.ExitCode -ne 0) {
        if (Test-Path "$folder/checks.log") { Get-Content "$folder/checks.log" }
        throw "$Mode exited with $($process.ExitCode)"
    }
    Write-Host "PASS $Mode"
}

function Assert-LumaExport([string]$File, [int]$Width, [int]$Height, [string]$Video, [string]$Audio, [double]$Duration = 2) {
    $result = Invoke-LumaTool "ffprobe.exe" @("-v","error","-show_entries","stream=codec_type,codec_name,width,height:format=duration","-of","json","$folder/$File") | Out-String | ConvertFrom-Json
    $v = @($result.streams | Where-Object codec_type -eq "video")
    $a = @($result.streams | Where-Object codec_type -eq "audio")
    $seconds = [double]::Parse($result.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    if ($v.Count -ne 1 -or $a.Count -ne 1 -or $v[0].width -ne $Width -or $v[0].height -ne $Height -or
        $v[0].codec_name -ne $Video -or $a[0].codec_name -ne $Audio -or [Math]::Abs($seconds - $Duration) -gt .04) {
        throw "Unexpected media in $File. $($result | ConvertTo-Json -Depth 5)"
    }
    Write-Host "PASS $File $Video/$Audio $Width x $Height $seconds s"
}

Invoke-LumaSmoke "--preview-test" "$folder/clip.mp4"
Invoke-LumaSmoke "--r7-test" $folder
if(!(Select-String -LiteralPath "$folder/checks.log" -SimpleMatch "PASS autosave, recovery and external change protection" -Quiet)){
    throw "R7 test stopped before completion"
}
Get-Content "$folder/checks.log"
Assert-LumaExport "overlap.mp4" 320 180 "h264" "aac"
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-ss","0.6","-i","$folder/overlap.mp4","-t","0.2","-ac","1","-ar","8000","-f","s16le","$folder/mix.pcm")
$samples=[IO.File]::ReadAllBytes("$folder/mix.pcm")
foreach($hz in 310,440,620,930){
    $re=0.0
    $im=0.0
    for($i=0;$i -lt 1600;$i++){
        $v=[BitConverter]::ToInt16($samples,$i*2)
        $phase=2*[Math]::PI*$i*$hz/8000
        $re+=$v*[Math]::Cos($phase)
        $im+=$v*[Math]::Sin($phase)
    }
    if([Math]::Sqrt($re*$re+$im*$im)/1600 -lt 100){throw "Missing $hz Hz from exported mix"}
    Write-Host "PASS simultaneous audio at $hz Hz"
}
Assert-LumaExport "portrait.mp4" 1080 1920 "h264" "aac"
Assert-LumaExport "low.mov" 640 360 "h264" "aac"
Assert-LumaExport "high.webm" 640 360 "vp9" "opus"

Assert-LumaExport "layers.mp4" 1280 720 "h264" "aac"
Assert-LumaExport "art.webm" 640 360 "vp9" "opus"
foreach($i in 0,1){
    Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-ss","$i.5","-i","$folder/layers.mp4","-frames:v","1","-vf","scale=800:450","$folder/composite$i.png")
}


Assert-LumaExport "mix.mp4" 640 360 "h264" "aac"
foreach($effect in "Dissolve","Fade to black","Fade to white","Slide","Wipe","Zoom","Fade","Push","Circle","Blur","Flash","Split"){
    Assert-LumaExport "$effect.mp4" 320 180 "h264" "aac"
}
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-ss","0.75","-i","$folder/mix.mp4","-frames:v","1","$folder/mid.png")


Assert-LumaExport "size-1920-1080.mp4" 2560 1440 "h264" "aac" 30
Assert-LumaExport "size-1080-1920.mp4" 1440 2560 "h264" "aac"
Assert-LumaExport "size-1080-1080.mp4" 1440 1440 "h264" "aac"
Assert-LumaExport "title.mp4" 640 360 "h264" "aac" 4
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-ss","1","-i","$folder/title.mp4","-frames:v","1","$folder/title.png")


foreach($join in "video-video","video-image","image-video","image-image","Dissolve","Wipe","Slide","Push","Zoom","Circle","Blur","Split"){
    Assert-LumaExport "$join.mp4" 320 180 "h264" "aac"
    $report = & "$bin/ffmpeg.exe" -nostdin -v info -i "$folder/$join.mp4" -an -vf "blackframe=amount=98:threshold=26" -f null - 2>&1 | Out-String
    if ($LASTEXITCODE -or $report.Contains("pblack:")) { throw "Unexpected black frame in $join" }
}
if ($LongRender) {
    $render=Join-Path $folder "four-hours.mp4"
    if(Test-Path -LiteralPath $render){throw "Choose a fresh test folder."}
    Invoke-LumaSmoke "--duration-test" $folder
    try{Assert-LumaExport "four-hours.mp4" 64 36 "h264" "aac" 14400}
    finally{Remove-Item -LiteralPath $render}
}


Assert-LumaExport "typography.mp4" 640 360 "h264" "aac"
foreach($at in "0.3","0.9","1.4"){
    Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-ss",$at,"-i","$folder/typography.mp4","-frames:v","1","$folder/text-$at.png")
}
