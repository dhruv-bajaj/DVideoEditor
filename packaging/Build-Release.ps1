# Run with PowerShell 7 from a Windows x64 checkout.
[CmdletBinding()]
param([string]$MediaTools, [string]$Compiler, [string]$OutputFolder, [switch]$SkipTests)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$version=([xml](Get-Content "$root/DVideoEditor.csproj" -Raw)).Project.PropertyGroup.Version
$tag='R'+([version]$version).Major
if(([version]$version).Minor){$tag+='.'+([version]$version).Minor}
$notes="R$(([version]$version).ToString(2)).md"
if(!(Test-Path "$root/releases/$notes")){$notes="$tag.md"}
if(!$OutputFolder){$OutputFolder="$root/out"}
$dist=(New-Item -ItemType Directory -Force -Path $OutputFolder).FullName
$app="$dist/$tag"
$zip="$dist/DVideoEditor-Portable.zip"
$setup="$dist/DVideoEditor-Setup.exe"
$verify="$dist/$tag-tested"
foreach($path in $app,$zip,$setup,$verify){
    if(Test-Path -LiteralPath $path){throw "Use an empty -OutputFolder to avoid overwriting $path"}
}
function Assert-Hash($path,$expected){
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $expected){throw "Unexpected SHA-256 for $path"}
}
if(!$MediaTools){
    $file="$dist/ffmpeg-9.0.2-essentials_build.zip"
    if(!(Test-Path $file)){
        Invoke-WebRequest 'https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip' -OutFile $file
    }
    Assert-Hash $file '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba'
    Expand-Archive -LiteralPath $file -DestinationPath "$dist/media"
    $MediaTools=(Get-ChildItem "$dist/media" -Recurse -File -Filter ffmpeg.exe | Select-Object -First 1).Directory.FullName
}
Assert-Hash "$MediaTools/ffmpeg.exe" '3256173F3F8BFFD7DF12227C68ADF68025EDB1832273A9530688A7BB1ED8EDEC'
Assert-Hash "$MediaTools/ffprobe.exe" 'F0D36ECBBDD3BCFAC3EFA078C96C7271C2E68B3810595552AC3B7F17E9A65C52'
$source="$dist/FFmpeg-9.0.2-source.tar.gz"
if(!(Test-Path $source)){
    Invoke-WebRequest 'https://codeload.github.com/FFmpeg/FFmpeg/tar.gz/946fcce07b6dcd0331c8cc609192aeff5e1924f8' -OutFile $source
}
Assert-Hash $source '0AA2B1DE2A5698B20A23E93D539A9A8E82CA0117496C5BDF05D198805F42BB3B'
dotnet publish "$root/DVideoEditor.csproj" -c Release -r win-x64 --self-contained true -o $app --nologo -p:ContinuousIntegrationBuild=true
if($LASTEXITCODE){throw 'dotnet publish failed'}
Copy-Item "$MediaTools/ffmpeg.exe","$MediaTools/ffprobe.exe","$PSScriptRoot/FFmpeg-LICENSE.txt","$PSScriptRoot/THIRD-PARTY.md","$root/README.md","$root/releases/$notes" -Destination $app
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $csc /nologo /target:winexe /optimize+ "/win32icon:$root\DVideoEditor.ico" "/out:$dist\$tag\DVideoEditor.Update.exe" /r:System.Runtime.Serialization.dll /r:System.Windows.Forms.dll "$PSScriptRoot\UpdateRunner.cs" "$PSScriptRoot\UpdateTrust.cs"
if($LASTEXITCODE){throw 'Update helper compilation failed'}
$cache=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{"$HOME/.nuget/packages"}
$frameworks=(Get-Content "$app/DVideoEditor.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach($framework in $frameworks){
    $pkg="$cache/$($framework.name.ToLowerInvariant()).runtime.win-x64/$($framework.version)"
    $license=Get-ChildItem -LiteralPath $pkg -File | Where-Object BaseName -eq 'LICENSE' | Select-Object -First 1
    if(!$license){throw "Missing runtime license in $pkg"}
    Copy-Item $license.FullName "$app/$($framework.name)-LICENSE.txt"
    if(Test-Path "$pkg/THIRD-PARTY-NOTICES.TXT"){Copy-Item "$pkg/THIRD-PARTY-NOTICES.TXT" "$app/$($framework.name)-NOTICES.txt"}
}
[IO.Compression.ZipFile]::CreateFromDirectory($app,$zip,[IO.Compression.CompressionLevel]::Fastest,$false)
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$verify)
foreach($f in Get-ChildItem $app -File -Recurse){
    Assert-Hash (Join-Path $verify ([IO.Path]::GetRelativePath($app,$f.FullName))) (Get-FileHash -LiteralPath $f.FullName).Hash
}
& "$PSScriptRoot/Build-Installer.ps1" -AppFolder $app -OutputFolder $dist -Version $version -Compiler $Compiler
if(!$SkipTests){
    & "$root/scripts/Test-R9.ps1" -AppFolder $verify -FixtureFolder "$dist/$tag-tests"
}
$lines=foreach($path in $setup,$zip,$source,"$root/releases/$notes"){
    (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()+'  '+(Split-Path $path -Leaf)
}
$lines | Set-Content -LiteralPath "$dist/SHA256SUMS.txt" -Encoding ascii
$lines
