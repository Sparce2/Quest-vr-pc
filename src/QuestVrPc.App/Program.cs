namespace QuestVrPc.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var settings = new ServerSettings();
        var autoStart = false;
        foreach (var arg in args)
        {
            if (arg == "--iniciar") autoStart = true;
            else if (arg.StartsWith("--porta=") && int.TryParse(arg[8..], out var port)) settings.TcpPort = port;
            else if (arg.StartsWith("--fps=") && int.TryParse(arg[6..], out var fps)) settings.Fps = fps;
        }
        Application.Run(new MainForm(settings, autoStart));
    }
}
