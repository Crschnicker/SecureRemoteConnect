using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SecureRemoteConnect.Agent.Capture;

public static class FrameEncoder
{
    private static readonly ImageCodecInfo JpegCodec = GetJpegCodec();

    public static byte[] EncodeFullFrame(byte[] bgraData, int width, int height, int stride, int quality = 60)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            var destStride = bitmapData.Stride;

            if (stride == destStride)
            {
                Marshal.Copy(bgraData, 0, bitmapData.Scan0, Math.Min(bgraData.Length, destStride * height));
            }
            else
            {
                var rowBytes = Math.Min(width * 4, Math.Min(stride, destStride));
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(bgraData, y * stride, bitmapData.Scan0 + y * destStride, rowBytes);
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }

        return CompressToJpeg(bitmap, quality);
    }

    public static byte[] EncodeDirtyRect(
        byte[] bgraData, int frameWidth, int frameHeight, int frameStride,
        CaptureRect rect, int quality = 60)
    {
        // Clamp rect to frame bounds
        var x = Math.Max(0, rect.X);
        var y = Math.Max(0, rect.Y);
        var w = Math.Min(rect.Width, frameWidth - x);
        var h = Math.Min(rect.Height, frameHeight - y);

        if (w <= 0 || h <= 0)
            return [];

        using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, w, h),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            var destStride = bitmapData.Stride;
            var srcBytesPerPixel = 4;
            var rowBytes = w * srcBytesPerPixel;

            for (var row = 0; row < h; row++)
            {
                var srcOffset = (y + row) * frameStride + x * srcBytesPerPixel;
                var destOffset = row * destStride;

                if (srcOffset + rowBytes > bgraData.Length)
                    break;

                Marshal.Copy(bgraData, srcOffset, bitmapData.Scan0 + destOffset, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }

        return CompressToJpeg(bitmap, quality);
    }

    private static byte[] CompressToJpeg(Bitmap bitmap, int quality)
    {
        using var stream = new MemoryStream();
        using var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        bitmap.Save(stream, JpegCodec, encoderParams);
        return stream.ToArray();
    }

    private static ImageCodecInfo GetJpegCodec()
    {
        var codecs = ImageCodecInfo.GetImageDecoders();
        return codecs.First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    }
}
