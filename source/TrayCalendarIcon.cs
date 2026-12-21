using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace OutlookAgenda;

internal static class TrayCalendarIcon
{
    public static Icon Create(Size size, Color foreground, TrayMeetingStatus meetingStatus, bool highContrast)
    {
        int extent = Math.Min(size.Width, size.Height);
        int originX = (size.Width - extent) / 2;
        int originY = (size.Height - extent) / 2;

        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var ink = new SolidBrush(highContrast ? foreground : GlyphColor(meetingStatus, foreground)))
        {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.Clear(Color.Transparent);

            int stroke = Math.Max(1, extent / 16);
            int At(int coordinate) => (extent * coordinate + 8) / 16;
            int left = originX + At(1);
            int right = originX + extent;
            int top = originY + At(3);
            int bottom = originY + extent;

            // Fill whole pixels at the requested size. A 16-pixel canvas has a one-pixel stroke.
            graphics.FillRectangle(ink, left, top, right - left, stroke);
            graphics.FillRectangle(ink, left, bottom - stroke, right - left, stroke);
            graphics.FillRectangle(ink, left, top, stroke, bottom - top);
            graphics.FillRectangle(ink, right - stroke, top, stroke, bottom - top);
            graphics.FillRectangle(ink, left, originY + At(7), right - left, stroke);
            graphics.FillRectangle(ink, originX + At(4), originY + At(1), stroke, At(3) - At(1));
            graphics.FillRectangle(ink, originX + At(10), originY + At(1), stroke, At(3) - At(1));
            graphics.FillRectangle(ink, originX + At(5), originY + At(12), At(11) - At(5), stroke);
        }

        return CreateIcon(bitmap);
    }

    private static Icon CreateIcon(Bitmap bitmap)
    {
        // Keep straight color data in the ICO. Bitmap.GetHicon premultiplies the pixels,
        // and Windows would apply their alpha a second time when drawing the tray icon.
        const int frameOffset = 22;
        const int bitmapHeaderSize = 40;
        int maskStride = (bitmap.Width + 31) / 32 * 4;
        var mask = new byte[maskStride * bitmap.Height];
        int frameSize = bitmapHeaderSize + bitmap.Width * bitmap.Height * 4 + mask.Length;
        using var stream = new MemoryStream(frameOffset + frameSize);
        using var writer = new BinaryWriter(stream);

        // ICONDIR and the single ICONDIRENTRY.
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write((byte)bitmap.Width);
        writer.Write((byte)bitmap.Height);
        writer.Write((ushort)0); // No indexed color table.
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(frameSize);
        writer.Write(frameOffset);

        // BITMAPINFOHEADER. The height includes both the color bitmap and the AND mask.
        writer.Write(bitmapHeaderSize);
        writer.Write(bitmap.Width);
        writer.Write(bitmap.Height * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0); // BI_RGB, uncompressed.
        writer.Write(0); // Optional image size for BI_RGB.
        writer.Write(0L); // Resolution.
        writer.Write(0L); // Palette size and important colors.

        for (int row = 0; row < bitmap.Height; row++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, bitmap.Height - 1 - row);
            writer.Write(pixel.A == 0 ? 0 : pixel.ToArgb());
            if (pixel.A == 0)
                mask[row * maskStride + x / 8] |= (byte)(0x80 >> (x % 8));
        }
        writer.Write(mask);
        writer.Flush();

        stream.Position = 0;
        return new Icon(stream, bitmap.Size);
    }

    private static Color GlyphColor(TrayMeetingStatus status, Color foreground) =>
        (status, foreground.GetBrightness() < 0.5f) switch
        {
            (TrayMeetingStatus.Busy, true) => Color.FromArgb(181, 27, 54),
            (TrayMeetingStatus.Busy, false) => Color.FromArgb(255, 97, 108),
            (TrayMeetingStatus.Upcoming, true) => Color.FromArgb(166, 75, 0),
            (TrayMeetingStatus.Upcoming, false) => Color.FromArgb(255, 164, 64),
            (TrayMeetingStatus.Free, true) => Color.FromArgb(0, 107, 60),
            (TrayMeetingStatus.Free, false) => Color.FromArgb(84, 214, 123),
            _ => foreground
        };
}
