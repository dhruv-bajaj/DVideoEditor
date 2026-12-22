# DVideoEditor

A native multitrack video editor for Windows x64. Edit on your PC, record narration, animate captions and export up to 2K. The installer and portable package include the .NET desktop runtime, FFmpeg and FFprobe.

[Product website](https://dhruv-bajaj.github.io/DVideoEditor/) · [Download installer](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Setup.exe) · [Download portable ZIP](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Portable.zip) · [Release notes](releases/R10.1.md) · [All releases](https://github.com/dhruv-bajaj/DVideoEditor/releases)

![DVideoEditor with a layered travel project](docs/editor.png)

## Install on Windows

1. Choose the **installer** for a Start menu shortcut, optional desktop shortcut, .dvideo file registration and an uninstaller. The default installation is for the current Windows account. For a **portable** copy, extract the whole ZIP into a new folder and run `DVideoEditor.exe`.
2. Both downloads are unsigned. Windows may display a publisher warning or block an unsigned build. Keep security protections enabled and contact your administrator if policy blocks installation. Before running the download, compare its SHA-256 hash with [SHA256SUMS.txt](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/SHA256SUMS.txt). A matching hash checks file integrity, not publisher identity.
3. Keep the media and project files outside the app folder. For R10, download R10.1 directly because the older update checker cannot read point releases. From R10.1 onward choose **Check for updates** to check GitHub manually. Close DVideoEditor before installing a newer release. Portable users should extract updates into a fresh folder.

Run this from the download folder in PowerShell, substituting the ZIP filename if needed.

```powershell
Get-FileHash .\DVideoEditor-Setup.exe -Algorithm SHA256
```

## Requirements

- Intel or AMD x64 Windows PC. Windows 11 recommended. Windows 10 build 17763 or newer may work but has not been verified across editions. No native ARM64, macOS or Linux build.
- 8 GB RAM and an SSD recommended. Allow 1 GB for the download and app plus additional workspace for footage, temporary renders and exports.
- At least 990 × 660 usable screen pixels after Windows scaling. 1366 × 768 or higher recommended.
- Windows media codecs for preview, and microphone permission for voiceover recording. H.264 MP4 is a good starting format.

## Make a video

1. Import a clip or use a template. Drop video, photos and audio onto the timeline. Press **Space** to play and **S** to split. Projects support 20 tracks and up to four hours.
2. Add voiceovers or overlapping soundtracks. Set volume, fades, mute and ducking. Use **Layers** to reorder images, video, shapes and text independently of timing.
3. Double-click media for visual cropping. Drop a clip into a shape, add animated GIFs or place a circular webcam overlay. Use **Animate** for entrance and exit motion. Add transitions between scenes.
4. Import SRT captions or type titles. Choose from 36 text looks, mix styles, and add typewriter, word or karaoke timing.
5. Press **Ctrl+S** to save a **.dvideo** project. It references the original files. To import an older project, use **Open → Import legacy project** and save a new copy. DVideoEditor retains the previous local settings folder for fonts, preferences and recovery.
6. Export MP4, MOV or WebM at 30 fps. Pick Low, Medium or High quality, up to 2560 × 1440 landscape, 1440 × 2560 portrait or 1440 × 1440 square.

## Build and test

Use PowerShell 7 on Windows x64 with the .NET 10 SDK and Inno Setup 6.7.4. Run the following from a clean checkout. The script downloads pinned media tools and the corresponding FFmpeg source snapshot, checks hashes, publishes a self-contained build, creates an installer and ZIP, verifies the extracted files, runs the Windows regression suite and generates checksums. Allow network access for the initial build.

```powershell
./packaging/Build-Release.ps1
```

Use an empty `-OutputFolder` for repeat builds. For focused visual checks, run `./scripts/Test-R9.ps1 -AppFolder out/R10.1 -VisualOnly`. The suite includes the R10 update feed, branding, legacy import and project save checks. Release packaging is local and does not automatically upload files.

## Source and notices

This repository is public. No license has been selected for DVideoEditor. Third-party components retain their own licenses. See [third-party notices](packaging/THIRD-PARTY.md).

[Report an issue](https://github.com/dhruv-bajaj/DVideoEditor/issues) with your Windows version, release number and steps to reproduce it. Remove personal information from screenshots and logs.
