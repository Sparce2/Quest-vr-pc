using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace QuestVrPc.Core;

/// <summary>
/// Protocolo QuestVR PC v1. Ver docs/PROTOCOLO.md.
/// Transporte: TCP. Cada mensagem = [1 byte tipo][4 bytes tamanho LE][payload].
/// </summary>
public static class Protocol
{
    public const int Version = 1;
    public const int DefaultTcpPort = 7777;
    public const int DefaultDiscoveryPort = 7778;
    public const string DiscoveryRequest = "QUESTVRPC_DISCOVER_V1";
    public const int MaxPayloadBytes = 8 * 1024 * 1024;

    public enum MessageType : byte
    {
        Hello = 1,      // celular -> PC (JSON)
        Welcome = 2,    // PC -> celular (JSON)
        VideoFrame = 3, // PC -> celular (cabecalho binario + JPEG)
        HeadPose = 4,   // celular -> PC (JSON)
        Ping = 5,       // qualquer lado (8 bytes: timestamp ms)
        Pong = 6,       // resposta ao Ping (mesmo timestamp)
        Control = 7,    // qualquer lado (JSON: recenter, quality, ...)
        Bye = 8,        // qualquer lado (sem payload)
        Gamepad = 9,    // celular -> PC (JSON: controle ligado no celular)
        Audio = 10,     // PC -> celular ([4B taxa Hz][PCM 16 bits estereo])
    }

    /// <summary>Modos de exibicao: tela plana (cinema) ou imersivo 360 (cabeca controla a camera).</summary>
    public static class ViewModes
    {
        public const string Flat = "flat";
        public const string Immersive = "immersive";
        public static bool IsValid(string? mode) => mode is Flat or Immersive;
        public static string Normalize(string? mode) => IsValid(mode) ? mode! : Immersive;
    }

    public sealed record Hello(string Device, int Protocol, int ScreenWidth, int ScreenHeight,
                               string Mode = ViewModes.Immersive,
                               string? DeviceId = null, bool Audio = false);
    public sealed record Welcome(string Server, int Protocol, int Width, int Height, int Fps, string Codec,
                                 string Mode = ViewModes.Immersive);
    public sealed record HeadPose(long Seq, long TimestampMs, double Qx, double Qy, double Qz, double Qw,
                                  double YawDeg, double PitchDeg, double RollDeg);
    public sealed record Control(string Action, string? Value = null);
    public sealed record DiscoveryReply(string Name, int Protocol, int TcpPort, string Host);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static byte[] EncodeJson<T>(MessageType type, T value)
        => Frame(type, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json)));

    public static T? DecodeJson<T>(ReadOnlySpan<byte> payload)
        => JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(payload), Json);

    public static byte[] Frame(MessageType type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayloadBytes) throw new ArgumentException("Payload grande demais.", nameof(payload));
        var buffer = new byte[5 + payload.Length];
        buffer[0] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1, 4), payload.Length);
        payload.CopyTo(buffer.AsSpan(5));
        return buffer;
    }

    /// <summary>Payload do VideoFrame: [8B timestamp ms][2B largura][2B altura][JPEG].</summary>
    public static byte[] EncodeVideoFrame(long timestampMs, int width, int height, ReadOnlySpan<byte> jpeg)
    {
        var payload = new byte[12 + jpeg.Length];
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(0, 8), timestampMs);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(10, 2), (ushort)height);
        jpeg.CopyTo(payload.AsSpan(12));
        return Frame(MessageType.VideoFrame, payload);
    }

    public static bool TryParseVideoHeader(ReadOnlySpan<byte> payload, out long timestampMs, out int width, out int height)
    {
        timestampMs = 0; width = 0; height = 0;
        if (payload.Length < 12) return false;
        timestampMs = BinaryPrimitives.ReadInt64LittleEndian(payload[..8]);
        width = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(8, 2));
        height = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(10, 2));
        return true;
    }

    public static byte[] EncodeAudio(int sampleRate, ReadOnlySpan<byte> pcm)
    {
        var payload = new byte[4 + pcm.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0, 4), sampleRate);
        pcm.CopyTo(payload.AsSpan(4));
        return Frame(MessageType.Audio, payload);
    }

    public static byte[] EncodePing(MessageType type, long timestampMs)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(payload, timestampMs);
        return Frame(type, payload);
    }

    /// <summary>Le uma mensagem completa do stream. Retorna null se a conexao fechou limpa.</summary>
    public static async Task<(MessageType Type, byte[] Payload)?> ReadMessageAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[5];
        var read = await ReadExactAsync(stream, header, ct).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < 5) throw new EndOfStreamException("Cabecalho incompleto.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1, 4));
        if (length < 0 || length > MaxPayloadBytes) throw new InvalidDataException($"Tamanho invalido: {length}");
        var payload = new byte[length];
        if (await ReadExactAsync(stream, payload, ct).ConfigureAwait(false) < length)
            throw new EndOfStreamException("Payload incompleto.");
        return ((MessageType)header[0], payload);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
