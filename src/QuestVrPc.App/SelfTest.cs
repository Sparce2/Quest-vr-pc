using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using QuestVrPc.Core;

namespace QuestVrPc.App;

/// <summary>
/// Teste de ponta a ponta usado no GitHub Actions: sobe o servidor de verdade,
/// conecta um "celular" falso pela própria máquina e confere o vídeo.
/// </summary>
internal static class SelfTest
{
    public static int Run(string reportPath)
    {
        var report = new StringBuilder();
        var code = 1;
        try
        {
            Task.Run(() => RunAsync(report)).GetAwaiter().GetResult();
            code = 0;
        }
        catch (Exception e)
        {
            report.AppendLine($"FALHOU: {e}");
        }
        try { Screenshot("janela.png", report); }
        catch (Exception e) { report.AppendLine($"FALHOU ao abrir a janela: {e}"); code = 1; }
        File.WriteAllText(reportPath, report.ToString());
        return code;
    }

    /// <summary>Abre a janela principal e guarda uma foto dela, para conferir o desenho.</summary>
    private static void Screenshot(string path, StringBuilder report)
    {
        var config = Path.Combine(Path.GetTempPath(), "questvr-autoteste.json");
        using var form = new MainForm(new ServerSettings(), config, false);
        form.Show();
        Application.DoEvents();
        using var image = new System.Drawing.Bitmap(form.Width, form.Height);
        form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        var problems = 0;
        CheckLayout(form, report, ref problems);
        report.AppendLine($"     janela {form.Width}x{form.Height}: {problems} item(ns) sobrepostos ou cortados");
        form.Close();
    }

    /// <summary>Aponta controles que se sobrepõem ou passam da borda.</summary>
    private static void CheckLayout(Control parent, StringBuilder report, ref int problems)
    {
        var children = parent.Controls.Cast<Control>().Where(c => c.Visible).ToList();
        static string Name(Control c) => $"{c.GetType().Name} '{c.Text.Split('\n')[0]}' {c.Bounds}";
        for (var i = 0; i < children.Count; i++)
        {
            var a = children[i];
            if (parent is Form or Panel && (a.Right > parent.ClientSize.Width || a.Left < 0))
            {
                problems++;
                report.AppendLine($"AVISO cortado: {Name(a)}");
            }
            foreach (var b in children.Skip(i + 1))
                if (a.Bounds.IntersectsWith(b.Bounds))
                {
                    problems++;
                    report.AppendLine($"AVISO sobreposto: {Name(a)} x {Name(b)}");
                }
            if (a is Panel) CheckLayout(a, report, ref problems);
        }
    }

    private static async Task RunAsync(StringBuilder report)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = timeout.Token;
        var settings = new ServerSettings { TcpPort = 17777, Width = 1280, Height = 720, Fps = 60 };
        using var server = new QuestVrServer(settings) { InjectInput = false };
        server.Log += m => { lock (report) report.AppendLine($"  servidor: {m}"); };
        server.Authorize = device => Task.FromResult(device == "autorizado");
        server.Start();

        // 1) Celular recusado não recebe nada da tela.
        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", settings.TcpPort, ct);
            var stream = client.GetStream();
            await Hello(stream, "intruso", ct);
            while (await Protocol.ReadMessageAsync(stream, ct) is { } msg && msg.Type != Protocol.MessageType.Bye)
                Require(msg.Type == Protocol.MessageType.Control, $"recusado recebeu {msg.Type}");
            report.AppendLine("OK   celular recusado não vê a tela");
        }

        // 2) Celular aceito: boas-vindas e vídeo JPEG.
        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", settings.TcpPort, ct);
            var stream = client.GetStream();
            await Hello(stream, "autorizado", ct);
            var welcomed = false;
            var frames = 0;
            var bytes = 0L;
            var watch = new Stopwatch();
            while (frames < 60)
            {
                var msg = await Protocol.ReadMessageAsync(stream, ct)
                          ?? throw new InvalidOperationException("conexão fechou antes do vídeo");
                if (msg.Type == Protocol.MessageType.Welcome) welcomed = true;
                if (msg.Type != Protocol.MessageType.VideoFrame) continue;
                Require(welcomed, "vídeo antes das boas-vindas");
                Require(Protocol.TryParseVideoHeader(msg.Payload, out _, out var w, out var h)
                        && w == 1280 && h == 720, "tamanho do quadro errado");
                Require(msg.Payload[12] == 0xFF && msg.Payload[13] == 0xD8, "quadro não é JPEG");
                if (frames++ == 0) watch.Start(); else bytes += msg.Payload.Length;
            }
            report.AppendLine($"OK   60 quadros: {59 / watch.Elapsed.TotalSeconds:0} FPS, " +
                              $"{bytes / 59 / 1024} KB por quadro (máquina de teste)");

            await stream.WriteAsync(Protocol.EncodeJson(Protocol.MessageType.Gamepad,
                new GamepadState(Ly: -1, Buttons: PadButtons.Cross)), ct);
            await stream.WriteAsync(Protocol.EncodeJson(Protocol.MessageType.HeadPose,
                new Protocol.HeadPose(1, 0, 0, 0, 0, 1, 10, 0, 0)), ct);
            await stream.WriteAsync(Protocol.Frame(Protocol.MessageType.Bye, ReadOnlySpan<byte>.Empty), ct);
        }
        server.Stop();

        using var capture = new ScreenCapture();
        var screen = Screen.PrimaryScreen!.Bounds;
        foreach (var (w, h, mode) in new[] { (1280, 720, 4), (1280, 720, 3), (screen.Width, screen.Height, 3) })
        {
            capture.StretchMode = mode;
            double copy = 0, encode = 0;
            for (var i = 0; i < 20; i++)
            {
                capture.CaptureJpeg(w, h, false);
                copy += capture.LastCopyMs;
                encode += capture.LastEncodeMs;
            }
            report.AppendLine($"     modo {mode} {w}x{h} (tela {Screen.PrimaryScreen!.Bounds.Width}x{Screen.PrimaryScreen.Bounds.Height}): " +
                              $"copiar {copy / 20:0.0} ms, JPEG {encode / 20:0.0} ms");
        }
    }

    private static async Task Hello(Stream stream, string device, CancellationToken ct)
        => await stream.WriteAsync(Protocol.EncodeJson(Protocol.MessageType.Hello,
            new Protocol.Hello(device, Protocol.Version, 2400, 1080, "flat", device, Audio: true)), ct);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
