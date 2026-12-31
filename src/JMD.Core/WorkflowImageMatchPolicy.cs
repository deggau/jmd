using System.Drawing;

namespace JMD.Core;

public static class WorkflowImageMatchPolicy
{
    // BGRA buffers, no padding. A match must be unique and nearly identical.
    public static Point? FindUnique(byte[] screen, int width, int height, byte[] template, int templateWidth, int templateHeight,
        CancellationToken cancellationToken = default)
    {
        if (width <= 0 || height <= 0 || templateWidth < 3 || templateHeight < 3 || templateWidth > width || templateHeight > height ||
            (long)width * height * 4 != screen.Length || (long)templateWidth * templateHeight * 4 != template.Length) return null;
        Point? first = null;
        for (var y = 0; y <= height - templateHeight; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x <= width - templateWidth; x++)
            {
                long sampleError = 0;
                for (var sy = 0; sy < 4; sy++)
                for (var sx = 0; sx < 4; sx++)
                {
                    var tx = sx * (templateWidth - 1) / 3; var ty = sy * (templateHeight - 1) / 3;
                    sampleError += Difference(((y + ty) * width + x + tx) * 4, (ty * templateWidth + tx) * 4);
                }
                if (sampleError > 16 * 3 * 255 * .015) continue;
                long error = 0; var limit = (long)(templateWidth * templateHeight * 3d * 255 * .015);
                for (var ty = 0; ty < templateHeight && error <= limit; ty++)
                {
                    for (var tx = 0; tx < templateWidth && error <= limit; tx++)
                        error += Difference(((y + ty) * width + x + tx) * 4, (ty * templateWidth + tx) * 4);
                }
                if (error > limit) continue;
                var candidate = new Point(x + templateWidth / 2, y + templateHeight / 2);
                if (first is { } previous && (Math.Abs(candidate.X - previous.X) >= Math.Max(2, templateWidth / 2) ||
                    Math.Abs(candidate.Y - previous.Y) >= Math.Max(2, templateHeight / 2))) return null;
                first ??= candidate;
            }
        }
        return first;

        int Difference(int sourceIndex, int targetIndex)
            => Math.Abs(screen[sourceIndex] - template[targetIndex]) + Math.Abs(screen[sourceIndex + 1] - template[targetIndex + 1]) +
               Math.Abs(screen[sourceIndex + 2] - template[targetIndex + 2]);
    }
}
