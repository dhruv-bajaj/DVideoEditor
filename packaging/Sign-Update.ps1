# Use only for the reviewed release. The private key stays in the publisher's Windows account.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$folder=(Resolve-Path -LiteralPath $Folder).Path
$setup=Get-Item -LiteralPath (Join-Path $folder 'DVideoEditor-Setup.exe')
$v=[version]$setup.VersionInfo.FileVersion.Trim()
$tag='R'+$v.Major
if($v.Minor){$tag+='.'+$v.Minor}
$hash=(Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash
$key=[Security.Cryptography.CngKey]::Open('DVideoEditor.UpdateSigning.v1')
try{
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    $payload="DVideoEditor win-x64`n$tag`nDVideoEditor-Setup.exe`n$($setup.Length)`n$hash`n"
    $signature=$signer.SignData([Text.Encoding]::UTF8.GetBytes($payload),[Security.Cryptography.HashAlgorithmName]::SHA256)
    $data=[ordered]@{Version=$tag;Size=$setup.Length;SHA256=$hash;Signature=[Convert]::ToBase64String($signature)}
    $file=Join-Path $folder 'update.json'
    $data | ConvertTo-Json -Compress | Set-Content -LiteralPath $file -Encoding utf8NoBOM
    $helper=Join-Path $folder "$tag/DVideoEditor.Update.exe"
    $p=Start-Process -FilePath $helper -WindowStyle Hidden -Wait -PassThru -ArgumentList '--verify', $v.ToString(2), ('"'+$folder+'"')
    if($p.ExitCode -ne 0){throw 'Update manifest verification failed'}
    $checksums=Join-Path $folder 'SHA256SUMS.txt'
    $lines=@(Get-Content -LiteralPath $checksums | Where-Object {$_ -notmatch '  update\.json$'})
    $lines+=((Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()+'  update.json')
    $lines | Set-Content -LiteralPath $checksums -Encoding ascii
}finally{
    if($signer){$signer.Dispose()}
    $key.Dispose()
}
