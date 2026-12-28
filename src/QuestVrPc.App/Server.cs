using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QuestVrPc.Core;

namespace QuestVrPc.App;

public sealed class ServerSettings
{
    public int TcpPort { get; set; } = Protocol.DefaultTcpPort;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int Fps { get; set; } = 30;
    public int JpegQuality { get; set; } = 72;
    public bool ForegroundWindowOnly { get; set; }
    public bool HeadMouseEnabled { get; set; } = true;
    public double Sensitivity { get; set; } = 12.0;
}

/// <summary>
/// Servidor QuestVR PC: descoberta UDP, um cliente por vez via TCP,
/// envia quadros JPEG no ritmo configurado (descarta quadro atrasado,
/// nunca enfileira) e recebe a pose da cabeca para mover o mouse.
/// </summary>
public sealed class QuestVrServer : IDisposable
{
    private readonly ServerSettings _settings;
    private readonly HeadMouseConverter _headMouse = new();
    private CancellationTokenSource? _cts;
    private TcpListener? _listener;
    private UdpClient? _discovery;

    public StreamStats Stats { get; } = new();
    public bool Running { get; private set; }
    public string? ConnectedDevice { get; private set; }

    public event Action<string>? Log;
    public event Action? StateChanged;

    public QuestVrServer(ServerSettings settings) => _settings = settings;

    public void Recenter() => _headMouse.Recenter();

    public void ApplySettings()
    {
        _headMouse.SensitivityPxPerDegree = _settings.Sensitivity;
        _headMouse.Enabled = _settings.HeadMouseEnabled;
    }

    public void Start()
    {
        if (Running) return;
        ApplySettings();
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, _settings.TcpPort);
        _listener.Start();
        Running = true;
        Log?.Invoke($"Servidor ligado na porta {_settings.TcpPort}. IPs deste PC: {string.Join(", ", LocalIps())}");
        _ = Task.Run(() => DiscoveryLoop(_cts.Token));
        _ = Task.Run(() => AcceptLoop(_cts.Token));
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (!Running) return;
        _cts?.Cancel();
        _listener?.Stop();
        _discovery?.Dispose();
        Running = false;
        ConnectedDevice = null;
        Log?.Invoke("Servidor parado.");
        StateChanged?.Invoke();
    }

    public static IEnumerable<string> LocalIps()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                    yield return addr.Address.ToString();
            }
        }
    }

    private async Task DiscoveryLoop(CancellationToken ct)
    {
        try
        {
            _discovery = new UdpClient(Protocol.DefaultDiscoveryPort);
            while (!ct.IsCancellationRequested)
            {
                var result = await _discovery.ReceiveAsync(ct).ConfigureAwait(false);
                if (!Discovery.IsDiscoveryRequest(result.Buffer)) continue;
                var reply = Discovery.BuildReply(
                    Environment.MachineName, _settings.TcpPort, LocalIps().FirstOrDefault() ?? "");
                await _discovery.SendAsync(reply, result.RemoteEndPoint, ct).ConfigureAwait(false);
                Log?.Invoke($"Descoberta respondida para {result.RemoteEndPoint.Address}.");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log?.Invoke($"Descoberta UDP parou: {ex.Message}"); }
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log?.Invoke($"Erro ao aceitar conexao: {ex.Message}"); continue; }

            try { await HandleClient(client, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log?.Invoke($"Cliente desconectou: {ex.Message}"); }
            finally
            {
                client.Dispose();
                ConnectedDevice = null;
                StateChanged?.Invoke();
            }
        }
    }

    private async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        client.NoDelay = true;
        client.SendBufferSize = 256 * 1024;
        var stream = client.GetStream();
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var first = await Protocol.ReadMessageAsync(stream, sessionCts.Token).ConfigureAwait(false);
        if (first is null || first.Value.Type != Protocol.MessageType.Hello)
            throw new InvalidDataException("Primeira mensagem nao foi o Hello.");
        var hello = Protocol.DecodeJson<Protocol.Hello>(first.Value.Payload)
                    ?? throw new InvalidDataException("Hello invalido.");
        if (hello.Protocol != Protocol.Version)
            Log?.Invoke($"Aviso: celular usa protocolo v{hello.Protocol}, PC usa v{Protocol.Version}.");

        ConnectedDevice = hello.Device;
        Log?.Invoke($"Celular conectado: {hello.Device} ({hello.ScreenWidth}x{hello.ScreenHeight}).");
        StateChanged?.Invoke();

        var welcome = new Protocol.Welcome(Environment.MachineName, Protocol.Version,
            _settings.Width, _settings.Height, _settings.Fps, "jpeg");
        await stream.WriteAsync(Protocol.EncodeJson(Protocol.MessageType.Welcome, welcome), sessionCts.Token)
            .ConfigureAwait(false);

        _headMouse.Recenter();
        var sendLock = new SemaphoreSlim(1, 1);
        async Task Send(byte[] data)
        {
            await sendLock.WaitAsync(sessionCts.Token).ConfigureAwait(false);
            try { await stream.WriteAsync(data, sessionCts.Token).ConfigureAwait(false); }
            finally { sendLock.Release(); }
        }

        var receive = ReceiveLoop(stream, Send, sessionCts);
        var video = VideoLoop(Send, sessionCts.Token);
        var ping = PingLoop(Send, sessionCts.Token);
        await Task.WhenAny(receive, video, ping).ConfigureAwait(false);
        sessionCts.Cancel();
    }

    private async Task ReceiveLoop(NetworkStream stream, Func<byte[], Task> send, CancellationTokenSource sessionCts)
    {
        while (!sessionCts.IsCancellationRequested)
        {
            var msg = await Protocol.ReadMessageAsync(stream, sessionCts.Token).ConfigureAwait(false);
            if (msg is null) return;
            switch (msg.Value.Type)
            {
                case Protocol.MessageType.HeadPose:
                    var pose = Protocol.DecodeJson<Protocol.HeadPose>(msg.Value.Payload);
                    if (pose is null) break;
                    Stats.RecordPose();
                    ApplySettings();
                    var (dx, dy) = _headMouse.Update(pose.YawDeg, pose.PitchDeg);
                    MouseInjector.Move(dx, dy);
                    break;
                case Protocol.MessageType.Ping:
                    if (msg.Value.Payload.Length == 8)
                        await send(Protocol.EncodePing(Protocol.MessageType.Pong,
                            BitConverter.ToInt64(msg.Value.Payload))).ConfigureAwait(false);
                    break;
                case Protocol.MessageType.Pong:
                    if (msg.Value.Payload.Length == 8)
                        Stats.RecordPing(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                                         - BitConverter.ToInt64(msg.Value.Payload));
                    break;
                case Protocol.MessageType.Control:
                    var control = Protocol.DecodeJson<Protocol.Control>(msg.Value.Payload);
                    if (control?.Action == "recenter") { Recenter(); Log?.Invoke("Visao centralizada pelo celular."); }
                    break;
                case Protocol.MessageType.Bye:
                    return;
            }
        }
    }

    private async Task VideoLoop(Func<byte[], Task> send, CancellationToken ct)
    {
        using var capture = new ScreenCapture();
        var frameInterval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(_settings.Fps, 5, 60));
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            capture.Quality = _settings.JpegQuality;
            var jpeg = capture.CaptureJpeg(_settings.Width, _settings.Height, _settings.ForegroundWindowOnly);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await send(Protocol.EncodeVideoFrame(nowMs, _settings.Width, _settings.Height, jpeg))
                .ConfigureAwait(false);
            Stats.RecordFrame(jpeg.Length, nowMs);
            var elapsed = DateTime.UtcNow - started;
            var wait = frameInterval - elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
        }
    }

    private async Task PingLoop(Func<byte[], Task> send, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            await send(Protocol.EncodePing(Protocol.MessageType.Ping,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
        }
    }

    public void Dispose() => Stop();
}
