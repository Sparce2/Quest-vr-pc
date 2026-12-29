using QuestVrPc.Core;

namespace QuestVrPc.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length == 2 && args[0] == "--autoteste") return SelfTest.Run(args[1]);

        var path = ServerSettings.DefaultPath;
        var settings = ServerSettings.Load(path);
        var autoStart = false;
        foreach (var arg in args)
        {
            if (arg == "--iniciar") autoStart = true;
            else if (arg.StartsWith("--porta=") && int.TryParse(arg[8..], out var port)) settings.TcpPort = port;
            else if (arg.StartsWith("--fps=") && int.TryParse(arg[6..], out var fps)) settings.Fps = fps;
        }
        Application.Run(new MainForm(settings.Sanitize(), path, autoStart));
        return 0;
    }
}
