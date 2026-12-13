using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace GraphicsShop;

public static class ImageResizer
{
    public static readonly string[] SupportedExtensions =
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

    /// <summary>
    /// Scales (w, h) proportionally so it fits the max box exactly on one side:
    /// if the image is proportionally taller than the box, height = maxHeight and width &lt;= maxWidth;
    /// if proportionally wider, width = maxWidth and height &lt; maxHeight.
    /// </summary>
    public static Size ComputeTargetSize(int width, int height, int maxWidth, int maxHeight)
    {
        // Compare aspect ratios with integer cross-multiplication to avoid rounding errors.
        bool widerThanBox = (long)width * maxHeight > (long)maxWidth * height;

        if (widerThanBox)
        {
            int newHeight = (int)Math.Round((double)height * maxWidth / width);
            return new Size(maxWidth, Math.Clamp(newHeight, 1, maxHeight));
        }
        else
        {
            int newWidth = (int)Math.Round((double)width * maxHeight / height);
            return new Size(Math.Clamp(newWidth, 1, maxWidth), maxHeight);
        }
    }

    public static void ResizeFile(string sourcePath, string targetPath, int maxWidth, int maxHeight)
    {
        using var source = Image.FromFile(sourcePath);
        var size = ComputeTargetSize(source.Width, source.Height, maxWidth, maxHeight);

        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        bitmap.SetResolution(source.HorizontalResolution, source.VerticalResolution);

        using (var g = Graphics.FromImage(bitmap))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY); // avoids dark edge artifacts
            g.DrawImage(source, new Rectangle(0, 0, size.Width, size.Height),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        }

        SaveInOriginalFormat(bitmap, targetPath);
    }

    private static void SaveInOriginalFormat(Bitmap bitmap, string targetPath)
    {
        string ext = Path.GetExtension(targetPath).ToLowerInvariant();
        switch (ext)
        {
            case ".jpg":
            case ".jpeg":
                var encoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using (var parameters = new EncoderParameters(1))
                {
                    parameters.Param[0] = new EncoderParameter(Encoder.Quality, 90L);
                    bitmap.Save(targetPath, encoder, parameters);
                }
                break;
            case ".png": bitmap.Save(targetPath, ImageFormat.Png); break;
            case ".bmp": bitmap.Save(targetPath, ImageFormat.Bmp); break;
            case ".gif": bitmap.Save(targetPath, ImageFormat.Gif); break;
            case ".tif":
            case ".tiff": bitmap.Save(targetPath, ImageFormat.Tiff); break;
            default: bitmap.Save(targetPath, ImageFormat.Png); break;
        }
    }
}
