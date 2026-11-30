using System.IO;
using System.Windows.Media.Imaging;

namespace MagickCrop.Helpers;

internal sealed class AnnotatedExportCache(Func<bool, bool, BitmapSource> render)
{
    private readonly Dictionary<(bool Markup, bool Measurements), Task<byte[]>> encodings = [];

    internal Task<byte[]> GetPngAsync(bool markup, bool measurements, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = (markup, measurements);
        if (!encodings.TryGetValue(key, out var encoding))
        {
            BitmapSource bitmap = render(markup, measurements);
            if (!bitmap.IsFrozen)
                bitmap.Freeze();
            encoding = Task.Run(() => EncodePng(bitmap));
            encodings.Add(key, encoding);
        }
        return encoding.WaitAsync(cancellationToken);
    }

    private static byte[] EncodePng(BitmapSource image)
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using MemoryStream stream = new();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
