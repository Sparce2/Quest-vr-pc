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
    private Bitmap? _scaled;
    private readonly ImageCodecInfo _jpegCodec;
    private EncoderParameters? _encoderParams;
    private int _lastQuality = -1;
    private readonly MemoryStream _buffer = new(512 * 1024);

    public int Quality { get; set; } = 82;
    public bool ShowCursor { get; set; } = true;
    public const int SmoothStretch = 4; // HALFTONE
    public const int FastStretch = 3;   // COLORONCOLOR
    public int StretchMode { get; set; } = SmoothStretch;
    public double LastCopyMs { get; private set; }
    public double LastEncodeMs { get; private set; }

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

        if (_scaled is null || _scaled.Width != targetWidth || _scaled.Height != targetHeight)
        {
            _scaled?.Dispose();
            _scaled = new Bitmap(targetWidth, targetHeight, PixelFormat.Format24bppRgb);
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        // Copia e redimensiona num passo só (StretchBlt), bem mais rápido
        // que copiar a tela inteira e reduzir depois com GDI+.
        using (var g = Graphics.FromImage(_scaled))
        {
            var target = g.GetHdc();
            var screen = GetDC(IntPtr.Zero);
            try
            {
                SetStretchBltMode(target, StretchMode);
                SetBrushOrgEx(target, 0, 0, IntPtr.Zero);
                if (!StretchBlt(target, 0, 0, targetWidth, targetHeight,
                        screen, bounds.X, bounds.Y, bounds.Width, bounds.Height, SrcCopy))
                    throw new InvalidOperationException("o Windows não deixou capturar a tela (bloqueada?)");
                if (ShowCursor) DrawCursor(target, bounds, targetWidth, targetHeight);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                g.ReleaseHdc(target);
            }
        }

        var quality = Math.Clamp(Quality, 10, 95);
        if (_encoderParams is null || _lastQuality != quality)
        {
            _encoderParams?.Dispose();
            _encoderParams = new EncoderParameters(1);
            _encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
            _lastQuality = quality;
        }

        LastCopyMs = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        _buffer.SetLength(0);
        _scaled.Save(_buffer, _jpegCodec, _encoderParams);
        LastEncodeMs = watch.Elapsed.TotalMilliseconds;
        return _buffer.ToArray();
    }

    /// <summary>A captura do Windows não inclui o ponteiro; desenha por cima (menus).</summary>
    private static void DrawCursor(IntPtr hdc, Rectangle bounds, int width, int height)
    {
        var info = new CursorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & CursorShowing) == 0) return; // jogo escondeu
        var x = (info.X - bounds.X) * width / bounds.Width;
        var y = (info.Y - bounds.Y) * height / bounds.Height;
        DrawIconEx(hdc, x, y, info.Cursor, 0, 0, 0, IntPtr.Zero, DiNormal);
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

    private const int SrcCopy = 0x00CC0020, CursorShowing = 1, DiNormal = 3;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public int X, Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr previous);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h,
        IntPtr source, int sx, int sy, int sw, int sh, int operation);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    public void Dispose()
    {
        _buffer.Dispose();
        _scaled?.Dispose();
        _encoderParams?.Dispose();
    }
}
