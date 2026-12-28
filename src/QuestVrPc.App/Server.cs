using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QuestVrPc.Core;

namespace QuestVrPc.App;

public sealed class ServerSettings
{
    public int TcpPort { get; set; } = Protocol.DefaultTcpPort;
    public int Width { get; set; } = 1600;
    public int Height { get; set; } = 900;
    public int Fps { get; set; } = 45;
    public int JpegQuality { get; set; } = 82;
    public bool ForegroundWindowOnly { get; set; }
    public bool HeadMouseEnabled { get; set; } = true;
    public double Sensitivity { get; set; } = 12.0;
    /// <summary>"flat" (tela plana/cinema) ou "immersive" (360, cabeca controla a camera).</summary>
    public string Mode { get; set; } = Protocol.ViewModes.Immersive;

    /// <summary>Perfis rapidos: resolucao, FPS e qualidade JPEG de uma vez.</summary>
    public void ApplyProfile(string profile)
    {
        (Width, Height, Fps, JpegQuality) = profile switch
        {
            "quality" => (1920, 1080, 30, 90),
            "performance" => (1280, 720, 60, 72),
            _ => (1600, 900, 45, 82), // equilibrado
        };
    }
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
    /// <summary>Modo trocado pelo celular (a interface se atualiza).</summary>
    public event Action<string>? ModeChanged;

    private Func<byte[], Task>? _sessionSend;

    /// <summary>Troca o modo e avisa o celular conectado, sem desconectar.</summary>
    public void SetMode(string mode)
    {
        mode = Protocol.ViewModes.Normalize(mode);
        if (_settings.Mode == mode) { ApplySettings(); return; }
        _settings.Mode = mode;
        ApplySettings();
        _headMouse.Recenter();
        Log?.Invoke(mode == Protocol.ViewModes.Flat
            ? "Modo Tela plana: monitor gigante no VR, cabeca nao gira a camera do jogo."
            : "Modo 360 Imersivo: cabeca controla a camera do jogo.");
        var send = _sessionSend;
        if (send is not null)
            _ = send(Protocol.EncodeJson(Protocol.MessageType.Control,
                new Protocol.Control("mode", mode)));
        ModeChanged?.Invoke(mode);
    }

    public QuestVrServer(ServerSettings settings) => _settings = settings;

    public void Recenter() => _headMouse.Recenter();

    public void ApplySettings()
    {
        _headMouse.SensitivityPxPerDegree = _settings.Sensitivity;
        // Na tela plana a cabeca NAO gira a camera do jogo (Death Stranding
        // e afins); so no modo 360 (Minecraft e afins).
        _headMouse.Enabled = _settings.HeadMouseEnabled
                             && _settings.Mode == Protocol.ViewModes.Immersive;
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
        // Buffers pequenos: quadro velho nao fica esperando na fila do
        // sistema; o que nao saiu, e descartado e substituido pelo novo.
        client.SendBufferSize = 64 * 1024;
        client.ReceiveBufferSize = 32 * 1024;
        var stream = client.GetStream();
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var first = await Protocol.ReadMessageAsync(stream, sessionCts.Token).ConfigureAwait(false);
        if (first is null || first.Value.Type != Protocol.MessageType.Hello)
            throw new InvalidDataException("Primeira mensagem nao foi o Hello.");
        var hello = Protocol.DecodeJson<Protocol.Hello>(first.Value.Payload)
                    ?? throw new InvalidDataException("Hello invalido.");
        if (hello.Protocol != Protocol.Version)
            Log?.Invoke($"Aviso: celular usa protocolo v{hello.Protocol}, PC usa v{Protocol.Version}.");

        if (Protocol.ViewModes.IsValid(hello.Mode)) _settings.Mode = hello.Mode;
        ApplySettings();
        ConnectedDevice = hello.Device;
        Log?.Invoke($"Celular conectado: {hello.Device} ({hello.ScreenWidth}x{hello.ScreenHeight}).");
        StateChanged?.Invoke();

        var welcome = new Protocol.Welcome(Environment.MachineName, Protocol.Version,
            _settings.Width, _settings.Height, _settings.Fps, "jpeg", _settings.Mode);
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

        _sessionSend = Send;
        try
        {
            var receive = ReceiveLoop(stream, Send, sessionCts);
            var video = VideoLoop(Send, sessionCts.Token);
            var ping = PingLoop(Send, sessionCts.Token);
            await Task.WhenAny(receive, video, ping).ConfigureAwait(false);
        }
        finally
        {
            _sessionSend = null;
            sessionCts.Cancel();
        }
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
                    else if (control?.Action == "mode" && Protocol.ViewModes.IsValid(control.Value))
                        SetMode(control.Value!);
                    break;
                case Protocol.MessageType.Bye:
                    return;
            }
        }
    }

    /// <summary>
    /// Captura e envio separados por um "slot" de um quadro so: se a rede
    /// atrasar, o quadro novo substitui o velho (descartado) em vez de
    /// enfileirar. E isso que mantem o atraso baixo mesmo com Wi-Fi fraco.
    /// </summary>
    private async Task VideoLoop(Func<byte[], Task> send, CancellationToken ct)
    {
        var latest = new LatestFrame();
        var capture = Task.Run(() => CaptureLoop(latest, ct), ct);
        var sender = SenderLoop(latest, send, ct);
        await Task.WhenAny(capture, sender).ConfigureAwait(false);
    }

    private sealed class LatestFrame
    {
        private readonly object _lock = new();
        private byte[]? _frame;
        private int _jpegBytes;
        private readonly SemaphoreSlim _ready = new(0, 1);

        /// <returns>true se um quadro anterior foi descartado sem enviar.</returns>
        public bool Put(byte[] frame, int jpegBytes)
        {
            lock (_lock)
            {
                var dropped = _frame is not null;
                _frame = frame;
                _jpegBytes = jpegBytes;
                if (_ready.CurrentCount == 0) _ready.Release();
                return dropped;
            }
        }

        public async Task<(byte[] Frame, int JpegBytes)> TakeAsync(CancellationToken ct)
        {
            await _ready.WaitAsync(ct).ConfigureAwait(false);
            lock (_lock)
            {
                var result = (_frame!, _jpegBytes);
                _frame = null;
                return result;
            }
        }
    }

    private void CaptureLoop(LatestFrame latest, CancellationToken ct)
    {
        using var capture = new ScreenCapture();
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            capture.Quality = _settings.JpegQuality;
            var jpeg = capture.CaptureJpeg(_settings.Width, _settings.Height, _settings.ForegroundWindowOnly);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var frame = Protocol.EncodeVideoFrame(nowMs, _settings.Width, _settings.Height, jpeg);
            if (latest.Put(frame, jpeg.Length)) Stats.RecordDropped();

            var interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(_settings.Fps, 5, 60));
            var wait = interval - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero)
            {
                // Espera curta e precisa, sem dormir alem do ritmo do FPS.
                if (ct.WaitHandle.WaitOne(wait)) break;
            }
        }
    }

    private async Task SenderLoop(LatestFrame latest, Func<byte[], Task> send, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (frame, jpegBytes) = await latest.TakeAsync(ct).ConfigureAwait(false);
            await send(frame).ConfigureAwait(false);
            Stats.RecordFrame(jpegBytes, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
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
