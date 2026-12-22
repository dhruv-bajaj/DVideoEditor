# DVideoEditor for Windows

**Windows x64 only · Windows 11 recommended**

Edit video on a multitrack timeline, record voiceovers, animate subtitles and export up to 2K. DVideoEditor runs natively on your PC. You can edit and export offline.

## Download for Windows

| Download | How to get started |
| --- | --- |
| **[Windows installer (recommended)](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Setup.exe)** | Run `DVideoEditor-Setup.exe` and follow the prompts. Open **DVideoEditor** from the Start menu. |
| [Portable ZIP](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Portable.zip) | Right-click the ZIP, choose **Extract All**, then run `DVideoEditor.exe` from the extracted folder. Keep the folder contents together. |

Both downloads include the .NET desktop runtime, FFmpeg and FFprobe. GitHub’s **Code → Download ZIP** contains the source code. Use the downloads above to run the app.

[Product website](https://dhruv-bajaj.github.io/DVideoEditor/) · [System requirements](#system-requirements) · [R10.1 release notes](releases/R10.1.md) · [All releases](https://github.com/dhruv-bajaj/DVideoEditor/releases)

![DVideoEditor with a layered travel project](docs/editor.png)

## Installation and updates

The installer sets up the app for your Windows account, registers `.dvideo` project files and includes an uninstaller. You can also choose a desktop shortcut.

**Upgrading from R10?** Download the update above. R10’s update checker only recognizes whole-number releases. Starting with R10.1, use **Check for updates** in the app.

Back up your projects and keep them and their source media outside the app folder. Close the editor before running a newer installer. For portable updates, extract the new ZIP into a fresh folder.

### Verify your download

Both downloads are unsigned. Windows may display a publisher warning or block installation. Keep security protections enabled and contact your administrator if a policy blocks the app.

In PowerShell, open your download folder and run the command for your file. Compare the result with the corresponding entry in [SHA256SUMS.txt](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/SHA256SUMS.txt). A match confirms file integrity but cannot establish publisher identity.

```powershell
Get-FileHash .\DVideoEditor-Setup.exe -Algorithm SHA256
Get-FileHash .\DVideoEditor-Portable.zip -Algorithm SHA256
```

## System requirements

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

## Style subtitles and navigate the timeline

Select a subtitle and open **Styles and effects**. Choose **Fit text** for a tight background, **Full width** to span the caption box, or **Layer** to fill the entire box. Padding can go down to zero.

Choose **Apply to all captions** to copy the style across editable caption tracks. Each cue keeps its words, timing and position. Locked clips and locked or hidden tracks are skipped. Press **Ctrl+Z** once to undo the batch.

| Shortcut | Action |
| --- | --- |
| Shift+click | Select a range on one track |
| Ctrl+click | Add or remove individual clips, including across tracks |
| Shift+mouse wheel | Scroll horizontally along the timeline |
| Ctrl+mouse wheel | Zoom the timeline under the pointer |
| Shift+Z | Fit the project in the timeline |

To style only the selected titles or captions, choose **Apply to selection**.

## Build and test

Use PowerShell 7 on Windows x64 with the .NET 10 SDK and Inno Setup 6.7.4. Run the following from a clean checkout. The script downloads pinned media tools and the corresponding FFmpeg source snapshot, checks hashes, publishes a self-contained build, creates an installer and ZIP, verifies the extracted files, runs the Windows regression suite and generates checksums. Allow network access for the initial build.

```powershell
./packaging/Build-Release.ps1
```

Use an empty `-OutputFolder` for repeat builds. For focused visual checks, run `./scripts/Test-R9.ps1 -AppFolder out/R10.1 -VisualOnly`. The suite includes the R10 update feed, branding, legacy import and project save checks. Release packaging is local and does not automatically upload files.

## Source and notices

This repository is public. No license has been selected for DVideoEditor. Third-party components retain their own licenses. See [third-party notices](packaging/THIRD-PARTY.md).

[Report an issue](https://github.com/dhruv-bajaj/DVideoEditor/issues) with your Windows version, release number and steps to reproduce it. Remove personal information from screenshots and logs.
