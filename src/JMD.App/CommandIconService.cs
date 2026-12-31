using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JMD.Core;
using Color = System.Windows.Media.Color;

namespace JMD.App;

internal static class CommandIconService
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.Ordinal);

    public static ImageSource Image(string commandId, string? customDataUrl = null)
    {
        try { if (WorkflowIconService.ToImageSource(customDataUrl) is { } image) return image; }
        catch (Exception exception) when (exception is NotSupportedException or System.Runtime.InteropServices.COMException)
        { /* An unreadable saved image falls back to the vector icon. */ }
        var key = CommandIconCatalog.All.ContainsKey(commandId) ? commandId : "workflow";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var icon = CommandIconCatalog.ForCommand(key);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(42, 47, 57)), null,
            new RectangleGeometry(new Rect(0, 0, 32, 32), 7, 7)));
        var foreground = (Color)System.Windows.Media.ColorConverter.ConvertFromString(icon.Color);
        var pen = new System.Windows.Media.Pen(new SolidColorBrush(foreground), 1.65) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var glyph = new DrawingGroup { Transform = new TranslateTransform(4, 4) };
        glyph.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(icon.Path))); drawing.Children.Add(glyph);
        var result = new DrawingImage(drawing); result.Freeze(); Cache[key] = result; return result;
    }

    public static string Import(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 5 * 1024 * 1024) throw new InvalidOperationException("Escolha uma imagem de até 5 MB.");
        var image = new BitmapImage();
        using (var stream = File.OpenRead(path))
        {
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 96; image.DecodePixelHeight = 96;
            image.StreamSource = stream; image.EndInit(); image.Freeze();
        }
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream(); encoder.Save(output);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }
}
