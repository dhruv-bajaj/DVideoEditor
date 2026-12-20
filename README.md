# Luma Studio

A native Windows video editor for organizing media, editing clips and exporting MP4 video on your PC.

[Download for Windows x64](https://github.com/dhruv-bajaj/GeneralVideoEditor/releases/latest) · [All releases](https://github.com/dhruv-bajaj/GeneralVideoEditor/releases)

[R1 features and limitations](releases/R1.md)

## Install on Windows

1. Sign in to GitHub with an account that has access to this private repository.
2. Open the latest release above. Under **Assets**, download the file named `Luma-R1-win-x64.zip`. The **Source code** archives contain the development files.
3. In File Explorer, right-click the downloaded ZIP and choose **Extract All**. Choose a folder you can write to, such as `Documents\Luma Studio`.
4. Open the extracted folder and double-click **Luma.exe**. Keep the DLLs, FFmpeg, FFprobe and other files together. The package includes the .NET runtime and media tools, so no separate SDK or installer is needed.
5. Optional — right-click **Luma.exe** and choose **Show more options → Send to → Desktop (create shortcut)**.

## Make your first video

1. Create a landscape, portrait or square project. Choose Import or drag an H.264 MP4 from File Explorer into the editor.
2. Press **Space** to play or pause. Click the ruler to seek. Select a clip and drag its ends to trim, or press **S** to split at the playhead. Drag a clip to reorder it.
3. Press **Ctrl+S** to save a `.luma` project. Keep the original videos in place. The project references those files by path.
4. Choose **Export MP4** and pick a different filename from the original. Output follows the project format (1920 × 1080, 1080 × 1920 or 1080 × 1080) at 30 fps with H.264 video and AAC audio. The planned 2K preset is not available yet.

## Updates and troubleshooting

- **Update** — close Luma, extract the newer release into a fresh folder and reopen your project. Keep your projects and source videos outside the app folder.
- **Missing files** — extract the whole ZIP again. Verify that `ffmpeg.exe` and `ffprobe.exe` are beside `Luma.exe`.
- **Preview unavailable** — try an H.264 MP4. Windows preview support depends on the source codec.
- **Windows blocks launch** — these builds are unsigned. Check the release source and ask your administrator for an approved build if application control blocks it. Keep Windows security protections enabled.
- **Remove the app** — close Luma and remove only the extracted program folder after checking it contains no projects or videos.
