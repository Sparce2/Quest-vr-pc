using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using QuestVrPc.Core;

namespace QuestVrPc.App;

/// <summary>
/// Servidor QuestVR PC: descoberta UDP, um cliente por vez via TCP,
/// envia quadros JPEG no ritmo configurado (descarta quadro atrasado,
/// nunca enfileira) e recebe a pose da cabeca para mover o mouse.
/// </summary>
public sealed class QuestVrServer : IDisposable
{
    private readonly ServerSettings _settings;
    private readonly HeadMouseConverter _headMouse = new();
    private readonly GamepadMapper _pad = new();
    private readonly object _padLock = new();
    private long _lastPadAt;

    /// <summary>Pergunta à pessoa se um celular novo pode entrar. Sem isso, recusa.</summary>
    public Func<string, Task<bool>>? Authorize { get; set; }
    /// <summary>Algo que precisa ser salvo mudou (celular autorizado, modo).</summary>
    public event Action? SettingsChanged;
    /// <summary>Falso nos testes automáticos, para não mexer no mouse/teclado.</summary>
    public bool InjectInput { get; set; } = true;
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
        if (send is not null) _ = SendQuietly(send, Protocol.EncodeJson(Protocol.MessageType.Control,
            new Protocol.Control("mode", mode)));
        SettingsChanged?.Invoke();
        ModeChanged?.Invoke(mode);
    }

    private static async Task SendQuietly(Func<byte[], Task> send, byte[] data)
    {
        // Se a conexão caiu, o laço de leitura já cuida disso.
        try { await send(data).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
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
        ReleaseInput();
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
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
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

        // Quem conecta e não se apresenta não pode travar a fila.
        (Protocol.MessageType Type, byte[] Payload)? first;
        using (var helloCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            helloCts.CancelAfter(TimeSpan.FromSeconds(5));
            first = await Protocol.ReadMessageAsync(stream, helloCts.Token).ConfigureAwait(false);
        }
        if (first is null || first.Value.Type != Protocol.MessageType.Hello)
            throw new InvalidDataException("Primeira mensagem nao foi o Hello.");
        var hello = Protocol.DecodeJson<Protocol.Hello>(first.Value.Payload)
                    ?? throw new InvalidDataException("Hello invalido.");
        if (hello.Protocol != Protocol.Version)
            Log?.Invoke($"Aviso: celular usa protocolo v{hello.Protocol}, PC usa v{Protocol.Version}.");

        var sendLock = new SemaphoreSlim(1, 1);
        async Task Send(byte[] data)
        {
            await sendLock.WaitAsync(sessionCts.Token).ConfigureAwait(false);
            try { await stream.WriteAsync(data, sessionCts.Token).ConfigureAwait(false); }
            finally { sendLock.Release(); }
        }

        if (!await IsAllowed(hello, Send).ConfigureAwait(false))
        {
            Log?.Invoke($"Conexão recusada: {hello.Device}.");
            await Send(Protocol.Frame(Protocol.MessageType.Bye, ReadOnlySpan<byte>.Empty)).ConfigureAwait(false);
            return;
        }

        if (Protocol.ViewModes.IsValid(hello.Mode)) _settings.Mode = hello.Mode;
        ApplySettings();
        Stats.Reset();
        ConnectedDevice = hello.Device;
        Log?.Invoke($"Celular conectado: {hello.Device} ({hello.ScreenWidth}x{hello.ScreenHeight}).");
        StateChanged?.Invoke();

        await Send(Protocol.EncodeJson(Protocol.MessageType.Welcome, new Protocol.Welcome(
            Environment.MachineName, Protocol.Version,
            _settings.Width, _settings.Height, _settings.Fps, "jpeg", _settings.Mode))).ConfigureAwait(false);

        _headMouse.Recenter();
        _sessionSend = Send;
        try
        {
            var tasks = new List<Task>
            {
                ReceiveLoop(stream, Send, sessionCts),
                VideoLoop(Send, sessionCts.Token),
                PingLoop(Send, sessionCts.Token),
            };
            if (hello.Audio && _settings.SendAudio) tasks.Add(AudioLoop(Send, sessionCts.Token));
            var ended = await Task.WhenAny(tasks).ConfigureAwait(false);
            await ended.ConfigureAwait(false); // mostra o motivo no registro
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log?.Invoke("O celular parou de responder; conexão encerrada.");
        }
        finally
        {
            _sessionSend = null;
            sessionCts.Cancel();
            ReleaseInput();
        }
    }

    private async Task<bool> IsAllowed(Protocol.Hello hello, Func<byte[], Task> send)
    {
        if (!_settings.RequireApproval) return true;
        var id = string.IsNullOrWhiteSpace(hello.DeviceId) ? null : hello.DeviceId;
        lock (_settings.TrustedDevices)
            if (id is not null && _settings.TrustedDevices.Contains(id)) return true;
        if (Authorize is null) return false;
        await send(Protocol.EncodeJson(Protocol.MessageType.Control, new Protocol.Control("approval")))
            .ConfigureAwait(false);
        if (!await Authorize(hello.Device).ConfigureAwait(false)) return false;
        if (id is not null)
        {
            lock (_settings.TrustedDevices) _settings.TrustedDevices.Add(id);
            SettingsChanged?.Invoke();
        }
        return true;
    }

    private async Task ReceiveLoop(NetworkStream stream, Func<byte[], Task> send, CancellationTokenSource sessionCts)
    {
        using var alive = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
        while (!sessionCts.IsCancellationRequested)
        {
            // O celular manda Ping a cada 1 s: silêncio longo = conexão morta.
            alive.CancelAfter(TimeSpan.FromSeconds(8));
            var msg = await Protocol.ReadMessageAsync(stream, alive.Token).ConfigureAwait(false);
            if (msg is null) return;
            switch (msg.Value.Type)
            {
                case Protocol.MessageType.HeadPose:
                    var pose = Protocol.DecodeJson<Protocol.HeadPose>(msg.Value.Payload);
                    if (pose is null) break;
                    Stats.RecordPose();
                    ApplySettings();
                    var (dx, dy) = _headMouse.Update(pose.YawDeg, pose.PitchDeg);
                    if (InjectInput) InputInjector.Move(dx, dy);
                    break;
                case Protocol.MessageType.Gamepad:
                    var state = Protocol.DecodeJson<GamepadState>(msg.Value.Payload);
                    if (state is not null && _settings.GamepadEnabled) ApplyGamepad(state);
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

    private void ApplyGamepad(GamepadState state)
    {
        lock (_padLock)
        {
            var now = Stopwatch.GetTimestamp();
            var seconds = _lastPadAt == 0 ? 0 : (now - _lastPadAt) / (double)Stopwatch.Frequency;
            _lastPadAt = now;
            var actions = _pad.Update(state);
            var (dx, dy) = _pad.Look(seconds);
            if (!InjectInput) return;
            InputInjector.Apply(actions);
            InputInjector.Move(dx, dy);
        }
    }

    /// <summary>Solta tudo que o controle do celular estiver segurando.</summary>
    private void ReleaseInput()
    {
        lock (_padLock)
        {
            var actions = _pad.ReleaseAll();
            _lastPadAt = 0;
            if (InjectInput) InputInjector.Apply(actions);
        }
    }

    private async Task AudioLoop(Func<byte[], Task> send, CancellationToken ct)
    {
        // Fila curta: se a rede atrasar, o som velho é jogado fora.
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(6)
            { FullMode = BoundedChannelFullMode.DropOldest });
        AudioCapture? capture = null;
        try
        {
            capture = new AudioCapture((rate, pcm) => queue.Writer.TryWrite(Protocol.EncodeAudio(rate, pcm)));
        }
        catch (Exception e)
        {
            Log?.Invoke($"Sem som: não consegui capturar o áudio do PC ({e.Message}).");
        }
        try
        {
            // Sem áudio, a tarefa só espera (não derruba o vídeo).
            await foreach (var packet in queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                await send(packet).ConfigureAwait(false);
        }
        finally { capture?.Dispose(); }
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

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

    private void CaptureLoop(LatestFrame latest, CancellationToken ct)
    {
        using var capture = new ScreenCapture();
        var watch = new Stopwatch();
        var failing = false;
        double average = 0;
        var fast = false;
        var tuned = (0, 0, 0);
        // Sem isto o Windows só acorda a cada ~15 ms e 45/60 FPS não saem.
        timeBeginPeriod(1);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                watch.Restart();
                var interval = 1000.0 / Math.Clamp(_settings.Fps, 5, 60);
                try
                {
                    capture.Quality = _settings.JpegQuality;
                    capture.ShowCursor = _settings.ShowCursor;
                    var (width, height) = (_settings.Width, _settings.Height);
                    if (tuned != (width, height, _settings.Fps))
                    {
                        tuned = (width, height, _settings.Fps);
                        (fast, average) = (false, 0);
                    }
                    capture.StretchMode = fast ? ScreenCapture.FastStretch : ScreenCapture.SmoothStretch;
                    var jpeg = capture.CaptureJpeg(width, height, _settings.ForegroundWindowOnly);
                    var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var frame = Protocol.EncodeVideoFrame(nowMs, width, height, jpeg);
                    if (latest.Put(frame, jpeg.Length)) Stats.RecordDropped();
                    failing = false;
                    // PC sem fôlego para o FPS pedido: troca o redimensionamento
                    // bonito pelo rápido.
                    var took = capture.LastCopyMs + capture.LastEncodeMs;
                    average = average == 0 ? took : average * 0.9 + took * 0.1;
                    if (!fast && average > interval * 1.3)
                    {
                        fast = true;
                        Log?.Invoke($"Captura levando {average:0} ms: usando redimensionamento rápido.");
                    }
                }
                catch (Exception e)
                {
                    // Tela bloqueada, aviso do Windows etc.: tenta de novo sem derrubar a conexão.
                    if (!failing) Log?.Invoke($"Captura pausada: {e.Message}");
                    failing = true;
                    interval = 500;
                }

                var wait = interval - watch.Elapsed.TotalMilliseconds;
                if (wait >= 1 && ct.WaitHandle.WaitOne((int)wait)) break;
            }
        }
        finally { timeEndPeriod(1); }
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
            // Controle mudo há mais de 1 s com tecla segurada: solta (app em 2º plano).
            await Task.Delay(1000, ct).ConfigureAwait(false);
            lock (_padLock)
            {
                if (_pad.AnyHeld && Stopwatch.GetElapsedTime(_lastPadAt).TotalSeconds > 1) ReleaseInput();
            }
            await send(Protocol.EncodePing(Protocol.MessageType.Ping,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
        }
    }

    public void Dispose() => Stop();
}
