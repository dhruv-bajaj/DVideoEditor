# Publishing DVideoEditor updates

R10.3 introduces automatic checks for the latest stable GitHub release. A Windows installer creates the per-user installation marker. A portable copy never installs a downloaded setup program in place.

## Publisher steps

1. Update the project version, release notes, website link and local highlights in `WhatsNew.cs`. Build and test the release using `Build-Release.ps1` from a clean checkout.
2. Review the binaries. On the publisher account, run `./packaging/Sign-Update.ps1 -Folder out` with the same output folder as the release build. Use PowerShell 7. The script signs the Windows installer metadata, checks it with the standalone helper, and updates `SHA256SUMS.txt`.
3. Publish the installer, portable ZIP, FFmpeg source archive, release notes, checksums and `update.json` together under the corresponding tag (for example `R10.3` or `R11`). Verify the asset digests and tag before announcing the release.

## Signing and recovery

The publisher's Windows account holds a non-exportable ECDSA P-256 key named `DVideoEditor.UpdateSigning.v1` in Windows CNG. Only the public key is in the repository. The editor and the independent helper check the signature over the platform, release tag, installer name, size and SHA-256 digest. The helper holds the verified installer open read-only while Setup runs. This signature is independent of Authenticode. Keep Windows protections enabled.

The key is tied to this Windows account and machine. Plan key rotation while the current key is available by shipping an update with the replacement public key signed by the original key. If access is lost, existing installations will require a manual installer download to trust a replacement key. Never commit signing secrets.

An interrupted or invalid download cannot be used as an installer. A failed installation reports the error. Reopen the current version to retry or run the official installer manually if repair is needed. Keep project backups and original media separate from the installation folder.
