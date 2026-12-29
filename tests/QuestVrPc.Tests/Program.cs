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

// --- Controle -> teclado e mouse ---
{
    var pad = new GamepadMapper();
    var a = pad.Update(new GamepadState(Ly: -1, Rt: 1, Buttons: PadButtons.Cross));
    Check("controle aperta W, clique e espaco", a.Count == 3 && a.All(x => x.Down));
    Check("mesmo estado nao repete", pad.Update(new GamepadState(Ly: -1, Rt: 1, Buttons: PadButtons.Cross)).Count == 0);
    var r = pad.ReleaseAll();
    Check("soltar tudo nao deixa tecla presa", r.Count == 3 && r.All(x => !x.Down) && !pad.AnyHeld);
    pad.Update(new GamepadState(Rx: 0.1));
    Check("analogico dentro da zona morta nao move", pad.Look(0.05) == (0, 0));
    pad.Update(new GamepadState(Rx: 1));
    Check("analogico no maximo move", pad.Look(0.02).Dx == 22);
    Check("atraso grande nao gera giro enorme", pad.Look(5).Dx <= 56);
}
{
    var state = Protocol.DecodeJson<GamepadState>("{\"lx\":0.5,\"buttons\":3}"u8);
    Check("controle do celular decodifica", state is { Lx: 0.5, Buttons: 3, Rt: 0 });
}

// --- Audio ---
{
    var input = new byte[8];
    BitConverter.TryWriteBytes(input.AsSpan(0), 1.5f);
    BitConverter.TryWriteBytes(input.AsSpan(4), -1f);
    var pcm = AudioConvert.ToPcm16Stereo(input, 2, true);
    Check("float estereo vira PCM16 com limite",
        pcm.Length == 4 && BitConverter.ToInt16(pcm, 0) == 32767 && BitConverter.ToInt16(pcm, 2) == -32767);
    var mono = AudioConvert.ToPcm16Stereo(input.AsSpan(4, 4), 1, true);
    Check("mono duplica nos dois lados", BitConverter.ToInt16(mono, 0) == BitConverter.ToInt16(mono, 2));
    var packet = Protocol.EncodeAudio(48000, pcm);
    Check("pacote de audio leva a taxa", packet[0] == 10 && BitConverter.ToInt32(packet, 5) == 48000);
}

// --- Configuracoes salvas ---
{
    var path = Path.Combine(Path.GetTempPath(), $"questvr-{Guid.NewGuid():N}", "config.json");
    var s = new ServerSettings { Fps = 30, Sensitivity = 20, TrustedDevices = { "abc" } };
    s.Save(path);
    var back = ServerSettings.Load(path);
    Check("configuracao salva e volta", back.Fps == 30 && back.Sensitivity == 20 && back.TrustedDevices.Contains("abc"));
    File.WriteAllText(path, "{\"Fps\":9999,\"TcpPort\":-1,\"TrustedDevices\":null}");
    var fixedUp = ServerSettings.Load(path);
    Check("arquivo com valores ruins e corrigido",
        fixedUp.Fps == 60 && fixedUp.TcpPort == 7777 && fixedUp.TrustedDevices.Count == 0);
    File.WriteAllText(path, "lixo");
    Check("arquivo quebrado usa o padrao", ServerSettings.Load(path).Fps == 45);
    Directory.Delete(Path.GetDirectoryName(path)!, true);
}

Console.WriteLine(failures == 0 ? "\nTODOS OS TESTES PASSARAM" : $"\n{failures} TESTE(S) FALHARAM");
return failures == 0 ? 0 : 1;
