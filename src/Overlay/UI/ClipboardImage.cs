using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Overlay.UI;

/// <summary>Puts a picture file on the clipboard as a picture, the right way up.</summary>
internal static class ClipboardImage
{
    private static readonly string[] Extensions =
        [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic"];

    /// <summary>By name; webp and heic also need Windows to have their codec.</summary>
    public static bool IsPicture(string name) =>
        Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    public static void Set(string path) => Clipboard.SetImage(Load(path));

    public static BitmapSource Load(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

        // Phones save the sensor's pixels and note which way up they go; apps pasting a bitmap can't know.
        int orientation = 1;
        if (frame.Metadata is BitmapMetadata metadata)
        {
            foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
            {
                try
                {
                    if (metadata.GetQuery(query) is ushort value) { orientation = value; break; }
                }
                catch (Exception ex) when (ex is NotSupportedException or ArgumentException
                    or System.Runtime.InteropServices.COMException) { }
            }
        }
        double angle = orientation switch { 3 or 4 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 };
        bool mirrored = orientation is 2 or 4 or 5 or 7;
        if (angle == 0 && !mirrored) return frame;

        var turn = new TransformGroup();
        turn.Children.Add(new RotateTransform(angle));
        if (mirrored) turn.Children.Add(new ScaleTransform(-1, 1));
        return new TransformedBitmap(frame, turn);
    }
}
