using System.Diagnostics;

namespace StreamQuest;

internal sealed class ScrcpyService
{
    private readonly AdbService _adb;

    public ScrcpyService(AdbService adb) => _adb = adb;

    public string? Locate()
    {
        var configured = Environment.GetEnvironmentVariable("STREAMQUEST_SCRCPY");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var bundledDirectories = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "scrcpy-stable"),
            Path.Combine(AppContext.BaseDirectory, "tools", "scrcpy")
        };
        foreach (var bundledDirectory in bundledDirectories.Where(Directory.Exists))
        {
            var bundled = Directory.EnumerateFiles(bundledDirectory, "scrcpy.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (bundled is not null)
            {
                return bundled;
            }
        }

        var fromPath = Environment.GetEnvironmentVariable("PATH")
            ?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.Combine(path.Trim(), "scrcpy.exe"))
            .FirstOrDefault(File.Exists);
        return fromPath;
    }

    public Process Start(AndroidDevice device, bool fullScreen, bool singleEye)
    {
        if (!device.IsReady)
        {
            throw new InvalidOperationException("El Quest debe aparecer como autorizado antes de iniciar la transmisión.");
        }

        if (!_adb.Locate() || _adb.AdbPath is null)
        {
            throw new FileNotFoundException("No se encontró adb.exe.");
        }

        var scrcpy = Locate() ?? throw new FileNotFoundException(
            "No se encontró scrcpy.exe. Ejecuta scripts\\install-scrcpy.ps1 o define STREAMQUEST_SCRCPY.");
        var arguments = new List<string>
        {
            "--serial", Quote(device.Serial),
            "--video-bit-rate=16M",
            $"--max-size={(singleEye ? 1024 : 1920)}",
            "--max-fps=60",
            "--no-audio",
            "--no-control",
            "--render-driver=opengl",
            "--window-title", Quote("Quest 3 · Stream Quest")
        };
        if (fullScreen)
        {
            arguments.Add("--fullscreen");
        }
        if (singleEye)
        {
            // Quest 3 presenta dos vistas de 2064x2208 lado a lado (4128x2208).
            // El recorte se aplica sobre la resolución nativa, antes de escalar.
            arguments.Add("--crop=2064:2208:0:0");
        }

        var startInfo = new ProcessStartInfo(scrcpy, string.Join(' ', arguments))
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(scrcpy)!,
            CreateNoWindow = true
        };
        startInfo.Environment["ADB"] = _adb.AdbPath;

        return Process.Start(startInfo) ?? throw new InvalidOperationException("No se pudo iniciar scrcpy.");
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";
}
