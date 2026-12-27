# GraphicsShop

GraphicsShop is a multi-purpose graphics editing tool for Windows. It can split and splice videos, and has two bulk tools for working with whole folders of files at once, found under the **Bulk** menu.

## Video Split and Splice

Cuts videos into pieces and joins videos end to end.

Open each video with **File → Open Video...**. Up to 8 appear as thumbnails, in two rows of four. Click a thumbnail to load it into the player underneath, or its **×** to remove it.

**Renaming:** double-click a thumbnail's name, press **F2**, or right-click and choose **Rename**. Press **Enter** to keep the new name or **Esc** to cancel. This doesn't rename the file on disk.

**Playing:** use **Play/Pause**, and click or drag on the timeline to move through the video. The timeline has a line for every second; on videos too long for that to be readable (a few minutes or more), the lines are spaced further apart.

**Splitting:** pause where you want to cut and click **Split**. The video is replaced by two thumbnails named after the cut: splitting `beach` at 0:03 gives `beach to 0:03` and `beach from 0:03`.

**Splicing:** tick the box in the corner of two thumbnails, then click the **Splice** icon on the left. The boxes show **1** and **2**, the order the videos will play in, which is the order you ticked them. The result is added as a new thumbnail and the two originals stay. Splice again to join more.

**Splice & blur** does the same, but the picture blurs over the last half second before the join and clears over the half second after it.

**Fading:** click **Fade** under the player to make the video there fade to black over its last second. Click it again (**Remove fade**) to undo it. The sound isn't faded.

**Titles:** pause where you want text to appear and choose **Overlays → Text**. A one-second title is added to the title track, the line under the timeline. Click it there to change its text, font, size and timing, or to remove it. Titles start very large, shrink to their chosen size over the **Shrinks over** time, then stay at that size for the **Stay for** time. They follow the video through splits and splices, and size is relative to the picture, so a title looks the same on any video.

**Saving:** **File → Save Video As...** saves the video in the player as an MP4. Splits, splices, effects and titles are only turned into a real video at this point, so they are instant until then, but the files they came from must stay where they are.

- Blurs, fades and titles make saving take longer. How much depends on the picture size and how long they last, not on the length of the video.
- The original videos are not changed.
- A saved splice uses the first video's frame size and rate (up to 3840 pixels on the longer side). Videos of a different shape are fitted inside that frame with black bars.
- Which formats open depends on the codecs installed in Windows. MP4 (H.264) works on standard editions; some HEVC, MKV or older AVI files may need an extra codec.

**Projects:** **File → Save Project** (**Ctrl+S**) keeps everything in the window as a `.gshop` file: all the clips with their names, order, cuts, splices, effects and titles, which are ticked, and what is in the player and where it is paused. **Save Project As...** saves it under another name, and **Open Project...** brings it back, replacing what is in the window.

- A project refers to your video files; it doesn't contain them. To move or copy a project to another place or computer, take the videos along in the same arrangement of folders.
- If a video can't be found, or has been replaced by a different one, you are asked where it is. You can also open the project without the clips that use it.
- You are asked about unsaved changes before closing the app or opening another project.

## Bulk Resize

**Bulk → Resize...** makes resized copies of every image in a folder.

Choose a source folder, a target folder, and a maximum width and height in pixels, then click **Go**. Each image is scaled proportionally to fit that size exactly on one side:

- Images that are taller in proportion than the maximum size get the maximum height, with a width at or below the maximum width.
- Images that are wider in proportion get the maximum width, with a height below the maximum height.

For example, with a maximum of 800 × 600, a 3000 × 4000 photo becomes 450 × 600 and a 1920 × 1080 photo becomes 800 × 450. Small images are enlarged in the same way.

- Supported formats: JPEG, PNG, BMP, GIF and TIFF. Copies keep their original file name and format (JPEGs are saved at quality 90).
- The originals are not changed. Files with the same name in the target folder are overwritten.
- Only files directly in the source folder are processed, not subfolders. The source and target folders must be different.

## Bulk Rename

**Bulk → Rename...** renames every file in a folder to a base name followed by a sequential number.

Choose a folder, enter a base name and a start number, then click **Go**. After you confirm, files are renamed in alphabetical order of their current names, with no space between the base name and the number, and each keeps its file extension. For example, with base name `photo` and start number `1`:

| Before    | After        |
|-----------|--------------|
| `a.jpg`   | `photo1.jpg` |
| `b.png`   | `photo2.png` |
| `c.txt`   | `photo3.txt` |

- Renames can't be undone, so you're asked to confirm first.
- A file whose current name matches one of the new names is handled safely: it is simply renamed to its own new number.
- If a file can't be renamed (for example because another program has it open), you get a list of the files affected and they keep their original names.
- The base name can't contain spaces. Numbers aren't zero-padded (`photo9` is followed by `photo10`).
- Hidden and system files such as `desktop.ini` and `Thumbs.db`, and subfolders, are left alone.

## Requirements

- Windows 10 version 2004 or later, or Windows 11 (N editions need the Media Feature Pack for video)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) to build and run

## Building and running

```powershell
dotnet run --project path\to\GraphicsShop
```

Or open `GraphicsShop.csproj` in Visual Studio and press F5.
