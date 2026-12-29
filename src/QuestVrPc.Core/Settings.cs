using System.Text.Json;

namespace QuestVrPc.Core;

/// <summary>Configurações do servidor, salvas em disco entre uma abertura e outra.</summary>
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
    /// <summary>"flat" (tela plana/cinema) ou "immersive" (360, a cabeça controla a câmera).</summary>
    public string Mode { get; set; } = Protocol.ViewModes.Immersive;
    public bool SendAudio { get; set; } = true;
    public bool GamepadEnabled { get; set; } = true;
    public bool ShowCursor { get; set; } = true;
    /// <summary>Celular novo só entra depois de um "Sim" no PC.</summary>
    public bool RequireApproval { get; set; } = true;
    public List<string> TrustedDevices { get; set; } = new();

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuestVrPc", "config.json");

    /// <summary>Perfis rápidos: resolução, FPS e qualidade JPEG de uma vez.</summary>
    public void ApplyProfile(string profile)
    {
        (Width, Height, Fps, JpegQuality) = profile switch
        {
            "quality" => (1920, 1080, 30, 90),
            "performance" => (1280, 720, 60, 72),
            _ => (1600, 900, 45, 82), // equilibrado
        };
    }

    /// <summary>Mantém os valores dentro do que o programa aceita (arquivo pode ter sido editado).</summary>
    public ServerSettings Sanitize()
    {
        if (TcpPort is < 1 or > 65535) TcpPort = Protocol.DefaultTcpPort;
        Width = Math.Clamp(Width, 320, 3840);
        Height = Math.Clamp(Height, 240, 2160);
        Fps = Math.Clamp(Fps, 10, 60);
        JpegQuality = Math.Clamp(JpegQuality, 30, 95);
        Sensitivity = double.IsFinite(Sensitivity) ? Math.Clamp(Sensitivity, 2, 40) : 12;
        Mode = Protocol.ViewModes.Normalize(Mode);
        TrustedDevices ??= new();
        return this;
    }

    public static ServerSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return (JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(path))
                        ?? new ServerSettings()).Sanitize();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new ServerSettings();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
