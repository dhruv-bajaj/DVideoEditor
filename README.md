# DVideoEditor for Windows

**Windows x64 only · Windows 11 recommended**

Edit video on a multitrack timeline, record voiceovers, animate subtitles and export up to 2K. DVideoEditor runs natively on your PC. You can edit and export offline.

## Download for Windows

| Download | How to get started |
| --- | --- |
| **[Windows installer (recommended)](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Setup.exe)** | Run `DVideoEditor-Setup.exe` and follow the prompts. Open **DVideoEditor** from the Start menu. |
| [Portable ZIP](https://github.com/dhruv-bajaj/DVideoEditor/releases/latest/download/DVideoEditor-Portable.zip) | Right-click the ZIP, choose **Extract All**, then run `DVideoEditor.exe` from the extracted folder. Keep the folder contents together. |

Both downloads include the .NET desktop runtime, FFmpeg and FFprobe. GitHub’s **Code → Download ZIP** contains the source code. Use the downloads above to run the app.

[Product website](https://dhruv-bajaj.github.io/DVideoEditor/) · [Core features](#core-features) · [Framing presets](#framing-presets) · [Shortcuts](#keyboard-and-mouse-shortcuts) · [System requirements](#system-requirements) · [Release notes](https://github.com/dhruv-bajaj/DVideoEditor/releases)

![DVideoEditor editing a layered motion title](docs/editor.png)

## Core features

### Workspace and appearance

- **Dark is the default.** Use the sun or moon beside **Export** to change themes. The editor saves this choice locally and keeps project colors unchanged.
- Use the left sidebar for **Media**, **Text**, **Elements**, **Audio**, **Captions** and **Effects**. Click an active tool again to hide its panel. Use the split-panel button beside the outward arrow to hide or show the inspector.
- Open **File** for project actions, templates and resizing. Click the project name to rename it. Select a clip to see the relevant controls on the right.
- Double-click text on the canvas to edit it. The floating toolbar offers font, size, formatting, alignment, color and animation.

### Projects, templates and media

- Start with a blank **16:9 landscape**, **9:16 portrait** or **1:1 square** canvas. Set the background color, resize the workspace panels or collapse them for more preview space.
- Preview four editable templates. Create a project from a template or insert its scenes into an existing edit. Replace media placeholders and customize text, colors and timing.
- Click the ratio above the preview or use **File → Resize canvas**. Choose 16:9, 9:16, 1:1, 4:5, 4:3, 21:9 or custom even dimensions up to 2560 × 1440 in either orientation. Keep the layer layout, fit or fill. Resize in place with undo or save a resized copy.
- Drag video, audio, images and animated GIFs from File Explorer. Search by filename, filter by media type, switch between cards and lists, preview assets and reuse them across scenes.
- Save local `.dvideo` projects, reopen recent edits, rename or duplicate projects, and import older `.luma` files. Autosave, crash recovery and up to 100 undo steps help protect your work.

**Keep your original media.** Project files reference footage, photos and recordings on disk. If you move a file, use **Relink** in the media library to reconnect it without rebuilding your edits.

### Multitrack timeline

- Use the track headers to lock, hide, mute or solo individual tracks. Choose **Compact**, **Normal** or **Tall** at the top left of the timeline.
- Arrange up to **20 tracks** and **4 hours** of video, images, graphics and audio. Use **Scenes** to navigate the main track or insert a background scene.
- Trim by dragging clip edges or enter precise start, duration and source in/out values. Split, duplicate, cut, copy, paste, delete and close gaps from the right-click menu.
- Select a range, toggle individual clips or drag a selection box. Move clips together, assign color labels, lock clips and rename or reorder tracks.
- Turn on **Snap** to align clips with nearby edges and the playhead. Use **Ripple** to shift later clips after edits, or ripple-delete a selection to close the gaps.
- Switch between **Edit** and **Preview** tabs. Choose the outward arrow or press **F10** for a resizable preview window. Drag it to a second display and keep editing on the main screen. Both views share the playhead and audio.
- Set playback speed to 0.5×, 1×, 1.5× or 2×. Scrub the ruler, step through frames or check the result in full screen.

### Preview performance

- Choose **Auto**, **Full**, **Half** or **Quarter** above the canvas. Auto adjusts resolution as playback speed changes. By default, pausing restores a full-quality frame from the original.
- Open **File → Performance** or click the performance status. Choose a hardware decoder or CPU, monitor preview FPS and dropped frames, and set memory and disk limits. If a driver has trouble, try **Use Windows compatibility player**.
- Videos above 1080p qualify for automatic 720p proxies by default. Right-click a video in Media or on the timeline to create, rebuild or cancel a proxy. Select 360p, 540p, 720p or 1080p in Performance. Keep original files available for audio and export.
- Complex sections render while idle. Select clips and choose **Render selected range** to prioritize their time span. Red marks pending sections, amber means rendering and green means ready. Full playback skips rendered sections. Turn off **Use available proxies** as well to inspect original video throughout playback.
- Change the cache folder or clear rendered sections and proxies independently. These are local preview files. Project saves and exports keep using original media.

### Markers and chapters

- Press **B** during playback to mark a fixed time. **Shift+B** marks a moment in the selected clip under the playhead. A clip marker follows the source when you move, split or retime the clip. Trimming hides out-of-range markers until you extend the clip again.
- Click a marker to jump, drag it to reposition, or right-click to edit its name, color, description, chapter flag or completion state. Enable **Snap** to align edits to markers.
- Open **Markers → Find and edit markers** to search your notes. Mark chapter boundaries with **Chapter**, then choose **Markers → Copy chapters** for a timestamped list. The editor adds an opening entry if needed and combines chapters in the same second. Markers never appear in rendered video.

### Editing several clips

- Select clips and use **Group** to select and move them together. Alt+click a timeline member to isolate it. **Link clips** keeps relative timing during moves while letting you edit the members independently. Ungroup or unlink from the right-click menu.
- Use **Copy attributes** on one clip, select destinations and choose **Paste attributes**. Pick compatible settings such as framing, appearance, typography, animation, transitions or audio. The destination media and wording stay intact.
- Open a track header menu and choose **Duplicate track** to make an independent copy with the same timing. Mute any duplicated audio you don't want to mix twice.

### Freeze, reverse and frame export

- Right-click a video under the playhead and choose **Freeze frame**. Enter the hold duration. The silent still shifts later clips on that track only. Unlock, ungroup or unlink affected clips before insertion.
- Choose **Reverse video** to create a reversed copy of the trimmed footage and its embedded audio. Separate audio tracks stay unchanged. The local 30 fps copy is limited to 2K. Long clips need processing time and temporary space.
- Keep generated media under `%LOCALAPPDATA%\LumaStudio\Derived` with the project when moving to another PC. Original files remain unchanged.
- Use **File → Export current frame** to render the composition at canvas resolution as PNG or JPEG, including visible layers and effects.

### Framing presets

Select a video or photo on the timeline and open **Clip** in the right-hand inspector. These presets keep the project canvas size unchanged.

![Clip framing presets in dark mode](docs/framing-dark.png) ![Clip framing presets in light mode](docs/framing-light.png)

| Preset | What it does |
| --- | --- |
| **Fill screen** | Fills the frame, cropping the edges when the aspect ratios differ. |
| **Fit with blur** | Shows the entire shot over a blurred version of the same footage. |
| **Fit with solid color** | Opens a color picker for the space around the full shot. |
| **Fit with image** | Opens a file picker and places the background image on a separate timeline layer. |
| **Smart crop** | Follows the subject in 9:16 using local analysis. Select a single video clip up to five minutes long. |
| **Custom framing** | Opens **Crop and reframe** to fine-tune the aspect ratio, position, zoom, blur or background. |

The automatic presets center the clip on the canvas and replace its previous placement, rotation and crop. Choose **Custom framing** to adjust a picture-in-picture layer within its existing bounds. Hidden and locked clips are skipped.

**Keep a full 16:9 shot in a 9:16 video.** Click the ratio above the preview and choose **Portrait 9:16 → Fit all media → Resize project**. Select the clip and click **Fit with blur**. Ctrl+click additional clips before applying the preset to frame several shots together.

**Change only the middle of a shot.** In a portrait project, select the shot and click **Fill screen**. Place the playhead at the start and end of the desired section, pressing **S** at each cut. Select only the middle segment and click **Fit with blur**. The surrounding segments stay cropped. Press Ctrl+Z to undo the preset.

**Clip → My framing presets** saves a named layout on this PC. Select another clip or several clips to apply it. Saved settings include placement, rotation, crop, zoom, solid color or blur, borders and shadows. Tracking paths and separate background media stay with their original projects.

**Clip → Corners, border and shadow** previews a corner radius, border color and width, shadow strength and offset. Apply to selected photos and videos. Existing shape masks keep their outlines.

**Layers → Social guides** shows approximate interface margins for Instagram Reels, YouTube Shorts or TikTok while editing. Keep important text inside the dashed box. These guides never export and actual platform layouts vary by device.

### Canvas, layers and cropping

- Move, resize and rotate objects directly in the preview. Set exact dimensions, position, rotation and opacity in **Layers**. Use aspect locks, alignment guides and safe areas for precise placement.
- Drag a layer above or below another, bring it to the front, send it to the back, hide it or lock its position. Visual stacking is independent of clip timing and audio.
- Select a video up to five minutes long and choose **Smart 9:16**. The editor analyzes motion and detail locally, follows the subject and suggests a zoom. Scrub to review the framing. A landscape or square project opens as a separate portrait copy when you save it. For manual control choose **9:16** in Crop, drag to pan and pinch or use Ctrl + wheel to zoom.
- Double-click a clip to zoom out to 10%, drag to reposition, and choose a color, blur, image or video background.
- To frame just one section vertically, split at both ends and choose **Crop → 9:16 → Fill** on the middle clip. The output canvas stays the same size. Apply framing to one clip, selected clips, a track or all videos. Image and video backgrounds are independent timeline layers.
- Use **Free crop and shapes** for a custom rectangle or mask. Set a photo as the background or extend its duration to match the audio.
- Create a picture-in-picture video with a circular webcam crop. Drop media onto a shape to frame it as a rounded rectangle, heart, star or another silhouette.
- Add shapes, lines, 15 built-in stickers, PNG overlays and looping GIFs. Customize fill and outline colors on shapes and built-in stickers.

### Transitions, motion and filters

- Add **Dissolve, Fade, Slide, Wipe, Push, Zoom, Circle, Blur, Flash** or **Split** between adjacent videos and images. Choose duration, easing and supported directions or fade colors. Apply a transition to one cut or all eligible cuts.
- Animate entrances and exits independently on video, photos, shapes, stickers and GIFs. Preview effects such as Pop, Bounce, Spin, Swing, Rise, Drop, Shake and Flip.
- Combine nine filter presets with brightness, contrast, saturation, warmth, tint, sepia and blur adjustments. Compare with the original before applying.
- Choose colors visually, sample a canvas pixel, enter RGB or hex values, adjust opacity or reuse recent and project colors.

### Titles, subtitles and animated lyrics

- Right-click a video and choose **Import embedded subtitles…** to extract an editable text track in sync with the clip. Image-based subtitles require OCR and cannot be imported.
- Open **Captions** to search and select timestamped cues. Edit wording with Enter to save, Shift+Enter for a new line or Esc to cancel. Choose **Review** to compare caption placement and formatting with the most common settings or a reference cue. Jump to differences to correct them.
- Right-click a clip and choose **Select all on track** to isolate a single layer. Center multiple captions or titles together, adjust their X and Y positions or change paragraph alignment in one operation.
- Add titles and timed captions, import or export SRT subtitles, and edit individual cue text and timing.
- Browse installed fonts, mark favorites or import TTF and OTF files. Start with 36 text presets, save custom styles and format individual words.
- Combine outlines, gradients, hollow lettering, shadows, glow, depth, reflections, curves and letter spacing. Choose **Fit text**, **Full width** or **Layer** for backgrounds and adjust padding down to zero.
- In **Animate text**, apply motion to a selection, all titles or all captions. Each clip keeps its wording, style and duration. Karaoke cues keep their own valid word timings.
- Animate a title as a whole, word by word or character by character. Add typewriter reveals, highlight karaoke lyrics with custom word timings, or loop effects such as float, pulse and flicker.
- Copy and paste formatting, style a selection, or choose **Apply to all captions**. Each cue keeps its words, timing and position. Locked clips and locked or hidden tracks are skipped. One Undo restores the batch.

### Audio and voiceovers

- Record a WAV voiceover from the default Windows microphone at the playhead while playback is paused. You can also import existing narration.
- Drop multiple audio files onto separate tracks and mix overlapping dialogue, music and sound effects in preview and export.
- Use waveforms to line up audio. Detach sound from video, set clip volume and fades, mute clips or tracks, and solo a track to hear it in isolation.
- Enable **Duck background music** to lower music to 25% while a foreground audio clip overlaps. Ducking follows clip timing, including pauses within the recording.

### Local export

Choose **Low**, **Medium** or **High** quality and **Project**, **Smaller** or **2K** resolution. Choose 24, 25, 30 (default), 50 or 60 fps for SDR video with 48 kHz stereo audio. The editing timeline stays at 30 fps.

| Format | Video codec | Audio codec |
| --- | --- | --- |
| MP4 or MOV | H.264 | AAC |
| WebM | VP9 | Opus |

Maximum output is **2560 × 1440** landscape, **1440 × 2560** portrait or **1440 × 1440** square.

- For MP4 and MOV, **Auto** checks the available hardware and uses CPU for short segments. You can choose NVIDIA NVENC, AMD AMF, Intel Quick Sync or CPU. A compatible GPU and driver are required for hardware acceleration. WebM uses CPU.
- Choose the entire project, a five-second sample at the playhead, a custom range or the time span of selected clips. Range exports include **all layers** in that interval. The editor checks the full project for missing media and unfilled slots.
- **Advanced settings** offers hardware decoding, parallel rendering, Windows notifications and opening the destination folder automatically. Format, size, quality, frame rate and encoder preferences persist across launches. Each export starts with the full timeline selected.
- Review estimated file size and disk space. Choose **Keep editing** to continue working on your project. Start another export to queue a snapshot. Open **Export → Queue & history** to inspect up to 20 jobs, remove a waiting export or retry a snapshot with its original files.
- The monitor displays the encoder, elapsed time, estimated time remaining and speed. Pause takes effect between render batches. Finish or cancel active jobs before closing. Interrupted exports can be retried from the beginning.

## Keyboard and mouse shortcuts

| Action | Shortcut |
| --- | --- |
| Play or pause | Space |
| Timeline marker / clip marker | B / Shift+B |
| Find markers | Ctrl+Shift+B |
| Previous / next marker | [ / ] |
| Group / ungroup | Ctrl+G / Ctrl+Shift+G |
| Link / unlink | Ctrl+J / Ctrl+Shift+J |
| Copy / paste attributes | Ctrl+Shift+C / Ctrl+Shift+V |
| Open or close the floating preview | F10 |
| Full-screen preview | F11 |
| Step one frame with the timeline focused | Left or Right arrow |
| Jump to the start or end | Home or End |
| Split at the playhead | S |
| Duplicate the selection | Ctrl+D |
| Select a range on one track | Shift+click |
| Add or remove individual clips | Ctrl+click |
| Scroll along the timeline | Shift+wheel or horizontal scroll |
| Zoom the timeline or canvas | Ctrl+wheel or pinch over the area |
| Fit the full timeline | Shift+Z |
| Copy or paste text formatting | Ctrl+Alt+C or Ctrl+Alt+V |
| Save the project | Ctrl+S |
| Undo or redo | Ctrl+Z or Ctrl+Y |

## Installation and updates

The installer sets up the app for your Windows account, registers `.dvideo` project files and includes an uninstaller. You can also choose a desktop shortcut.

**Upgrading from R10 through R10.2?** Run the latest Windows installer once to enable in-app updates. It reuses the existing installation folder for the same Windows account.

From R10.3, open **Check for updates** (under **?** from R10.5 onward) to control automatic checks and background downloads from GitHub. Choose **Update now** to save your work, install and reopen your project, or choose installation on exit. The installed app verifies signed release metadata and the installer hash before running Setup. Windows may still require confirmation. Portable users update by extracting a new ZIP.

**What’s New** appears once for each new version. Reopen it from **? → What’s New**.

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

## Build and test

Use PowerShell 7 on Windows x64 with the .NET 10 SDK and Inno Setup 6.7.4. Run the following from a clean checkout. The script downloads pinned media tools and the corresponding FFmpeg source snapshot, checks hashes, publishes a self-contained build, creates an installer and ZIP, verifies the extracted files, runs the Windows regression suite and generates checksums. Allow network access for the initial build.

```powershell
./packaging/Build-Release.ps1
```

Use an empty `-OutputFolder` for repeat builds. For focused visual checks, run `./scripts/Test-R9.ps1 -AppFolder out/R11.1 -VisualOnly`. The full suite covers playback, timeline editing, captions, project recovery, update checks and media exports. Release packaging is local and does not automatically upload files. The Windows .NET Framework compiler builds the independent update helper. Official updates also require the publisher’s Windows signing key. See [update publishing](packaging/UPDATES.md).

## Source and notices

This repository is public. No license has been selected for DVideoEditor. Third-party components retain their own licenses. See [third-party notices](packaging/THIRD-PARTY.md).

[Report an issue](https://github.com/dhruv-bajaj/DVideoEditor/issues) with your Windows version, release number and steps to reproduce it. Remove personal information from screenshots and logs.
