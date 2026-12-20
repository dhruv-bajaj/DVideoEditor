# Run from a Windows PowerShell prompt in the project root.
param([string]$AppFolder = "out/R1", [string]$FixtureFolder = "out/r1test")
$ErrorActionPreference = "Stop"
$bin = (Resolve-Path $AppFolder).Path
$folder = (New-Item -ItemType Directory -Path $FixtureFolder -Force).FullName
function Invoke-LumaTool([string]$Command, [string[]]$Arguments) {
    & (Join-Path $bin $Command) @Arguments
    if ($LASTEXITCODE) { throw "$Command exited with $LASTEXITCODE" }
}
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","testsrc2=s=640x360:r=30","-f","lavfi","-i","sine=frequency=440","-t","2","-c:v","libx264","-c:a","aac","$folder/clip.mp4")
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","color=s=480x640:c=red","-frames:v","1","$folder/still.png")
Invoke-LumaTool "ffmpeg.exe" @("-v","error","-y","-f","lavfi","-i","sine=frequency=310","-t","1","$folder/audio.wav")
function Invoke-LumaSmoke([string]$Mode, [string]$InputPath) {
    $process = Start-Process -FilePath "$bin/Luma.exe" -WorkingDirectory $bin -ArgumentList $Mode,("`"" + $InputPath + "`"") -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(90000)) { $process.Kill(); throw "Timeout in $Mode" }
    if ($process.ExitCode -ne 0) {
        if (Test-Path "$folder/checks.log") { Get-Content "$folder/checks.log" }
        throw "$Mode exited with $($process.ExitCode)"
    }
    Write-Host "PASS $Mode"
}
Invoke-LumaSmoke "--preview-test" "$folder/clip.mp4"
Invoke-LumaSmoke "--r1-test" $folder
Get-Content "$folder/checks.log"
$metadata = Invoke-LumaTool "ffprobe.exe" @("-v","error","-show_entries","stream=codec_name,width,height:format=duration","-of","json","$folder/portrait.mp4") | Out-String | ConvertFrom-Json
if ($metadata.streams[0].width -ne 1080 -or $metadata.streams[0].height -ne 1920 -or $metadata.streams[0].codec_name -ne "h264" -or $metadata.streams[1].codec_name -ne "aac" -or [Math]::Abs([double]$metadata.format.duration - 2) -gt .04) {
    throw "Unexpected mixed export format or duration"
}
Write-Host "PASS H.264 and AAC, portrait 1080 x 1920, duration $($metadata.format.duration) s"
