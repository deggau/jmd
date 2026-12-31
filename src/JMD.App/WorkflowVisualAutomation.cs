using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using JMD.Core;
using JMD.Windows;

namespace JMD.App;

internal static class WorkflowVisualAutomation
{
    public static Bitmap Capture(Rectangle bounds)
    {
        using var dpi = new WorkflowDpiScope();
        if (bounds.Width <= 0 || bounds.Height <= 0 || (long)bounds.Width * bounds.Height > 40_000_000)
            throw new InvalidOperationException("A região de captura é inválida ou excede 40 milhões de pixels.");
        var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    public static async Task<WorkflowRelativePoint?> FindImageAsync(IntPtr handle, string path, int timeoutMilliseconds, CancellationToken token)
    {
        if (!File.Exists(path)) throw new InvalidOperationException("A imagem de referência não foi encontrada. Selecione ou capture uma imagem na etapa.");
        using var source = new Bitmap(path);
        if (source.Width < 3 || source.Height < 3 || (long)source.Width * source.Height > 4_000_000)
            throw new InvalidOperationException("Use uma referência de ao menos 3 × 3 pixels e até 4 milhões de pixels.");
        using var reference = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(reference)) graphics.DrawImageUnscaled(source, 0, 0);
        var template = Pixels(reference);
        var watch = Stopwatch.StartNew();
        do
        {
            token.ThrowIfCancellationRequested();
            if (!WorkflowWindowAutomation.TryGetBounds(handle, out var bounds)) return null;
            using var screenshot = Capture(bounds);
            var pixels = Pixels(screenshot);
            var point = await Task.Run(() => WorkflowImageMatchPolicy.FindUnique(pixels, bounds.Width, bounds.Height,
                template, reference.Width, reference.Height, token), token);
            if (point is { } found) return WorkflowRelativePoint.FromScreenPoint(new System.Drawing.Point(bounds.Left + found.X, bounds.Top + found.Y), bounds);
            await Task.Delay(200, token);
        } while (watch.ElapsedMilliseconds < timeoutMilliseconds);
        return null;
    }

    private static byte[] Pixels(Bitmap image)
    {
        var data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[image.Width * image.Height * 4];
            for (var y = 0; y < image.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * image.Width * 4, image.Width * 4);
            return pixels;
        }
        finally { image.UnlockBits(data); }
    }

    public static async Task<string> ReadTextAsync(Rectangle bounds, CancellationToken token)
    {
        var path = Path.Combine(Path.GetTempPath(), $"jmd-ocr-{Guid.NewGuid():N}.png");
        try
        {
            using (var image = Capture(bounds)) image.Save(path, ImageFormat.Png);
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            start.ArgumentList.Add("-NoProfile"); start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-EncodedCommand"); start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(OcrScript)));
            start.Environment["JMD_OCR_INPUT"] = path;
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o OCR local do Windows.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0) throw new InvalidOperationException("Falha no OCR local do Windows: " + await error);
                return JsonSerializer.Deserialize<string>(await output) ?? "";
            }
            catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private const string OcrScript = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
        $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
        $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
        } | Select-Object -First 1
        function Await($operation, $type) {
            $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
            $task.GetAwaiter().GetResult()
        }
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:JMD_OCR_INPUT)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $bitmap = $null
        try {
            $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
            $bitmap = Await ($decoder.GetSoftwareBitmapAsync([Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8, [Windows.Graphics.Imaging.BitmapAlphaMode]::Premultiplied)) ([Windows.Graphics.Imaging.SoftwareBitmap])
            $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
            if ($null -eq $engine) { throw 'Nenhum idioma de OCR está instalado para o perfil do Windows.' }
            if ($bitmap.PixelWidth -gt [Windows.Media.Ocr.OcrEngine]::MaxImageDimension -or $bitmap.PixelHeight -gt [Windows.Media.Ocr.OcrEngine]::MaxImageDimension) { throw 'Reduza a região de captura para o OCR.' }
            $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
            ConvertTo-Json -InputObject ($result.Lines.Text -join "`n") -Compress
        }
        finally { if ($null -ne $bitmap) { $bitmap.Dispose() }; $stream.Dispose() }
        """;
}
