# GraphicsShop

GraphicsShop is a multi-purpose graphics editing tool for Windows. It can splice two videos into one, and has two bulk tools for working with whole folders of files at once, found under the **Bulk** menu.

## Video Splice

Joins two videos end to end into one.

1. Use **File → Open Video...** twice, once for each video. They appear side by side as thumbnails, each with its own **Play/Pause** and **Remove** buttons.
2. Click the **Splice** icon on the left. The left video plays first, then the right one. The two are replaced by the single spliced video, which you can play straight away.
3. Use **File → Save Video As...** to keep the result as an MP4.

- The original videos are not changed.
- The result uses the first video's frame size and rate (up to 3840 pixels on the longer side). A second video of a different shape is fitted inside that frame with black bars.
- To add another video to the end, open it after splicing and click **Splice** again.
- Which formats open depends on the codecs installed in Windows. MP4 (H.264) works on standard editions; some HEVC, MKV or older AVI files may need an extra codec.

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
