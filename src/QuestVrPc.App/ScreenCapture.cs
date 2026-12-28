using System.Drawing;
using System.Drawing.Imaging;

namespace QuestVrPc.App;

/// <summary>
/// Captura o monitor principal (ou a janela em primeiro plano) com GDI,
/// redimensiona e codifica em JPEG. Simples e sem codecs externos;
/// o caminho de upgrade (DXGI Desktop Duplication + H.264 NVENC/AMF)
/// esta documentado no README.
/// </summary>
public sealed class ScreenCapture : IDisposable
{
    private Bitmap? _frame;
    private Bitmap? _scaled;
    private readonly ImageCodecInfo _jpegCodec;
    private EncoderParameters? _encoderParams;

    public int Quality { get; set; } = 72;

    public ScreenCapture()
    {
        _jpegCodec = ImageCodecInfo.GetImageEncoders()
            .First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    }

    /// <summary>Captura e devolve os bytes JPEG no tamanho pedido.</summary>
    public byte[] CaptureJpeg(int targetWidth, int targetHeight, bool foregroundWindowOnly)
    {
        var bounds = foregroundWindowOnly ? ForegroundWindowBounds() : Screen.PrimaryScreen!.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) bounds = Screen.PrimaryScreen!.Bounds;

        _frame ??= new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        if (_frame.Width != bounds.Width || _frame.Height != bounds.Height)
        {
            _frame.Dispose();
            _frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        }

        using (var g = Graphics.FromImage(_frame))
        {
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        _scaled ??= new Bitmap(targetWidth, targetHeight, PixelFormat.Format24bppRgb);
        if (_scaled.Width != targetWidth || _scaled.Height != targetHeight)
        {
            _scaled.Dispose();
            _scaled = new Bitmap(targetWidth, targetHeight, PixelFormat.Format24bppRgb);
        }

        using (var g = Graphics.FromImage(_scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(_frame, 0, 0, targetWidth, targetHeight);
        }

        _encoderParams?.Dispose();
        _encoderParams = new EncoderParameters(1);
        _encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Clamp(Quality, 10, 95));

        using var ms = new MemoryStream();
        _scaled.Save(ms, _jpegCodec, _encoderParams);
        return ms.ToArray();
    }

    private static Rectangle ForegroundWindowBounds()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return Screen.PrimaryScreen!.Bounds;
        var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        // Janela minimizada ou minuscula: volta para o monitor inteiro.
        return bounds.Width < 320 || bounds.Height < 240 ? Screen.PrimaryScreen!.Bounds : bounds;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    public void Dispose()
    {
        _frame?.Dispose();
        _scaled?.Dispose();
        _encoderParams?.Dispose();
    }
}
