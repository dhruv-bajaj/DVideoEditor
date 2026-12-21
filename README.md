# Luma Studio

A native Windows video editor for projects up to four hours long. Use the timeline for layering video, photos, titles, shapes and captions on a multitrack timeline. Export MP4, MOV or WebM video on your PC.

[Download for Windows x64](https://github.com/dhruv-bajaj/GeneralVideoEditor/releases/latest) · [All releases](https://github.com/dhruv-bajaj/GeneralVideoEditor/releases)

[R9 layers, crop and sticker motion](releases/R9.md) · [R8 webcam crop, filters and stickers](releases/R8.md) · [R7 typography and text animation](releases/R7.md) · [R6 transitions, colors and four-hour projects](releases/R6.md) · [R5 templates, motion and 2K](releases/R5.md) · [R4 audio, transitions and shortcuts](releases/R4.md) · [R3 canvas and captions](releases/R3.md) · [R2 export guide](releases/R2.md) · [R1 features](releases/R1.md)

## Install on Windows

1. Sign in to GitHub with an account that has access to this private repository.
2. Open the latest release above. Under **Assets**, download `Luma-R9-win-x64.zip`. The **Source code** archives contain the development files.
3. In File Explorer, right-click the downloaded ZIP and choose **Extract All**. Choose a folder you can write to, such as `Documents\Luma Studio`.
4. Open the extracted folder and double-click **Luma.exe**. Keep the DLLs, FFmpeg, FFprobe and other files together. The package includes the .NET runtime and media tools, so no separate SDK or installer is needed.
5. Optional — right-click **Luma.exe** and choose **Show more options → Send to → Desktop (create shortcut)**.

## Make your first video

1. Create a landscape, portrait or square project, or choose **Templates** and replace the media placeholders. Choose Import or drop a file from File Explorer onto an empty position in a compatible track.
2. Press **Space** to play or pause. Click the ruler to seek. Select a clip and drag its ends to trim, or press **S** to split at the playhead. Use **+ Track** for overlays. Import audio to add a separate music track.
3. Pause and select a layer on the canvas to move, resize or rotate it. Choose **Animate** to set entrance and exit effects. Add **Text** or a **Shape** at the playhead. Right-click a title for **Styles and effects** or **Browse fonts**. Open **Captions** to type lyrics or import an SRT file.
4. Right-click a clip to edit its audio or choose a color label. Click **+** between adjacent video or image clips to preview a transition. Press **F1** for shortcuts. Save with **Ctrl+S** and keep your media files in place. Back up older projects before saving in R9.
5. Choose **Export**. Select MP4, MOV or WebM, then choose the resolution and **Low**, **Medium** or **High** quality. Save to a new file. Choose **2K** for 2560 × 1440 landscape, 1440 × 2560 portrait or 1440 × 1440 square.

## Arrange layers and crop media

Open **Layers** and drag the layer names to reorder what you see at the playhead. Right-click a video, photo or shape for **Set as background**. Double-click a video or image to crop it. Drop a video or photo onto a shape on the canvas to fill it. Pinch or use **Ctrl + mouse wheel** over the selected layer to resize it, over empty canvas to zoom the workspace, or over the timeline to zoom time.

## Make a webcam overlay

Place the background video on the main track. Drag your recording onto a visual track above it at the same time. Right-click the recording and choose **Place webcam in corner**. Drag the circle to move it and use a corner handle to resize. Use **Effects and filters** on either clip, or choose **Stickers** to add a shape, PNG or animated GIF.

## Updates and troubleshooting

- **Update** — close Luma, extract the newer release into a fresh folder and reopen your project. Keep your projects and source videos outside the app folder.
- **Missing files** — extract the whole ZIP again. Verify that `ffmpeg.exe` and `ffprobe.exe` are beside `Luma.exe`.
- **Preview unavailable** — try an H.264 MP4. Windows preview support depends on the source codec.
- **Windows blocks launch** — these builds are unsigned. Check the release source and ask your administrator for an approved build if application control blocks it. Keep Windows security protections enabled.
- **Remove the app** — close Luma and remove only the extracted program folder after checking it contains no projects or videos.
