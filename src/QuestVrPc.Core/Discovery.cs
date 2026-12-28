using System.Text;
using System.Text.Json;

namespace QuestVrPc.Core;

/// <summary>
/// Descoberta na rede local: o celular manda um broadcast UDP com
/// <see cref="Protocol.DiscoveryRequest"/> e o PC responde um JSON
/// com nome, porta TCP e protocolo. Simples de proposito (sem mDNS).
/// </summary>
public static class Discovery
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static bool IsDiscoveryRequest(ReadOnlySpan<byte> datagram)
        => Encoding.UTF8.GetString(datagram).Trim() == Protocol.DiscoveryRequest;

    public static byte[] BuildReply(string serverName, int tcpPort, string host)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new Protocol.DiscoveryReply(serverName, Protocol.Version, tcpPort, host), Json));

    public static Protocol.DiscoveryReply? ParseReply(ReadOnlySpan<byte> datagram)
    {
        try { return JsonSerializer.Deserialize<Protocol.DiscoveryReply>(Encoding.UTF8.GetString(datagram), Json); }
        catch (JsonException) { return null; }
    }
}
