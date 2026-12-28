using QuestVrPc.Core;

var failures = 0;
void Check(string name, bool condition)
{
    Console.WriteLine($"{(condition ? "OK  " : "FALHOU")} {name}");
    if (!condition) failures++;
}

// --- Protocolo: ida e volta pelo stream ---
{
    var hello = new Protocol.Hello("Redmi Note 11", Protocol.Version, 2400, 1080);
    var bytes = Protocol.EncodeJson(Protocol.MessageType.Hello, hello);
    using var ms = new MemoryStream(bytes);
    var msg = await Protocol.ReadMessageAsync(ms, CancellationToken.None);
    var back = msg is null ? null : Protocol.DecodeJson<Protocol.Hello>(msg.Value.Payload);
    Check("handshake Hello ida e volta", back == hello && msg!.Value.Type == Protocol.MessageType.Hello);
}
{
    var jpeg = new byte[] { 0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9 };
    var bytes = Protocol.EncodeVideoFrame(123456, 1280, 720, jpeg);
    using var ms = new MemoryStream(bytes);
    var msg = await Protocol.ReadMessageAsync(ms, CancellationToken.None);
    var ok = msg is not null
        && Protocol.TryParseVideoHeader(msg.Value.Payload, out var ts, out var w, out var h)
        && ts == 123456 && w == 1280 && h == 720
        && msg.Value.Payload.AsSpan(12).SequenceEqual(jpeg);
    Check("VideoFrame cabecalho + JPEG", ok);
}
{
    using var ms = new MemoryStream();
    var msg = await Protocol.ReadMessageAsync(ms, CancellationToken.None);
    Check("stream fechado retorna null", msg is null);
}
{
    var pose = new Protocol.HeadPose(7, 999, 0, 0, 0, 1, 10.5, -3.25, 0.5);
    var bytes = Protocol.EncodeJson(Protocol.MessageType.HeadPose, pose);
    using var ms = new MemoryStream(bytes);
    var msg = await Protocol.ReadMessageAsync(ms, CancellationToken.None);
    var back = msg is null ? null : Protocol.DecodeJson<Protocol.HeadPose>(msg.Value.Payload);
    Check("HeadPose ida e volta", back == pose);
}

// --- Cabeca -> mouse ---
Check("AngleDelta cruza 360", Math.Abs(HeadMouseConverter.AngleDelta(359, 1) - 2) < 1e-9);
Check("AngleDelta negativo", Math.Abs(HeadMouseConverter.AngleDelta(1, 359) + 2) < 1e-9);
{
    var c = new HeadMouseConverter { SensitivityPxPerDegree = 10, Smoothing = 0, DeadZoneDegrees = 0 };
    Check("primeira pose so referencia", c.Update(0, 0) == (0, 0));
    Check("virar direita move mouse direita", c.Update(2, 0).Dx == 20);
    Check("olhar cima move mouse cima", c.Update(2, 1).Dy == -10);
    c.Recenter();
    Check("recentralizar nao pula", c.Update(90, 45) == (0, 0));
    c.Enabled = false;
    Check("desligado nao move", c.Update(120, 45) == (0, 0));
}
{
    var c = new HeadMouseConverter { SensitivityPxPerDegree = 10, Smoothing = 0, DeadZoneDegrees = 0.1 };
    c.Update(0, 0);
    Check("zona morta ignora tremida", c.Update(0.05, 0.05) == (0, 0));
}

// --- Descoberta ---
Check("pedido de descoberta reconhecido",
    Discovery.IsDiscoveryRequest(System.Text.Encoding.UTF8.GetBytes(Protocol.DiscoveryRequest)));
Check("lixo nao e descoberta",
    !Discovery.IsDiscoveryRequest(System.Text.Encoding.UTF8.GetBytes("oi")));
{
    var reply = Discovery.ParseReply(Discovery.BuildReply("PC do Adao", 7777, "192.168.0.10"));
    Check("resposta de descoberta ida e volta",
        reply is { Name: "PC do Adao", TcpPort: 7777, Protocol: Protocol.Version });
    Check("resposta invalida retorna null", Discovery.ParseReply("nao-json"u8) is null);
}

// --- Estatisticas ---
{
    var s = new StreamStats();
    s.RecordFrame(1000, 0); s.RecordFrame(1000, 500); s.RecordFrame(1000, 1000);
    Check("fps na janela de 2s", Math.Abs(s.FramesPerSecond(1000) - 1.5) < 1e-9);
    Check("bytes somados", s.BytesSent == 3000);
}

// --- Modos Tela plana / 360 ---
Check("modo flat valido", Protocol.ViewModes.IsValid("flat"));
Check("modo immersive valido", Protocol.ViewModes.IsValid("immersive"));
Check("modo invalido normaliza p/ immersive", Protocol.ViewModes.Normalize("xyz") == "immersive");
{
    var hello = new Protocol.Hello("QuestVR", Protocol.Version, 2400, 1080, Protocol.ViewModes.Flat);
    var bytes = Protocol.EncodeJson(Protocol.MessageType.Hello, hello);
    using var ms = new MemoryStream(bytes);
    var msg = await Protocol.ReadMessageAsync(ms, CancellationToken.None);
    var back = msg is null ? null : Protocol.DecodeJson<Protocol.Hello>(msg.Value.Payload);
    Check("Hello com modo flat ida e volta", back == hello);
    var control = new Protocol.Control("mode", Protocol.ViewModes.Immersive);
    var cbytes = Protocol.EncodeJson(Protocol.MessageType.Control, control);
    using var cms = new MemoryStream(cbytes);
    var cmsg = await Protocol.ReadMessageAsync(cms, CancellationToken.None);
    var cback = cmsg is null ? null : Protocol.DecodeJson<Protocol.Control>(cmsg.Value.Payload);
    Check("Control mode ida e volta", cback == control);
}
{
    var s = new StreamStats();
    s.RecordFrame(125000, 0); s.RecordFrame(125000, 1000);
    s.RecordDropped(); s.RecordDropped();
    Check("bitrate Mb/s na janela", Math.Abs(s.MegabitsPerSecond(1000) - 1.0) < 1e-9);
    Check("quadros descartados contados", s.FramesDropped == 2);
}

Console.WriteLine(failures == 0 ? "\nTODOS OS TESTES PASSARAM" : $"\n{failures} TESTE(S) FALHARAM");
return failures == 0 ? 0 : 1;
