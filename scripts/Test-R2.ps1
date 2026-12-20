# Run from the project root with a published, self-contained R2 package.
param([string]$AppFolder = "out/R2", [string]$FixtureFolder = "out/r2test")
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
    $process = Start-Process -FilePath "$bin/Luma.exe" -WorkingDirectory $bin -ArgumentList $Mode,('"' + $InputPath + '"') -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(150000)) { $process.Kill(); throw "Timeout in $Mode" }
    if ($process.ExitCode -ne 0) {
        if (Test-Path "$folder/checks.log") { Get-Content "$folder/checks.log" }
        throw "$Mode exited with $($process.ExitCode)"
    }
    Write-Host "PASS $Mode"
}

function Assert-LumaExport([string]$File, [int]$Width, [int]$Height, [string]$Video, [string]$Audio) {
    $result = Invoke-LumaTool "ffprobe.exe" @("-v","error","-show_entries","stream=codec_type,codec_name,width,height:format=duration","-of","json","$folder/$File") | Out-String | ConvertFrom-Json
    $v = @($result.streams | Where-Object codec_type -eq "video")
    $a = @($result.streams | Where-Object codec_type -eq "audio")
    $seconds = [double]::Parse($result.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    if ($v.Count -ne 1 -or $a.Count -ne 1 -or $v[0].width -ne $Width -or $v[0].height -ne $Height -or
        $v[0].codec_name -ne $Video -or $a[0].codec_name -ne $Audio -or [Math]::Abs($seconds - 2) -gt .04) {
        throw "Unexpected media in $File. $($result | ConvertTo-Json -Depth 5)"
    }
    Write-Host "PASS $File $Video/$Audio $Width x $Height $seconds s"
}

Invoke-LumaSmoke "--preview-test" "$folder/clip.mp4"
Invoke-LumaSmoke "--r2-test" $folder
Get-Content "$folder/checks.log"
Assert-LumaExport "portrait.mp4" 1080 1920 "h264" "aac"
Assert-LumaExport "low.mov" 640 360 "h264" "aac"
Assert-LumaExport "high.webm" 640 360 "vp9" "opus"
