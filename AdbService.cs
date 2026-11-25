using System.Diagnostics;
using System.Text.RegularExpressions;

namespace StreamQuest;

internal sealed class AdbService
{
    private static readonly Regex ModelPattern = new(@"\bmodel:(?<model>\S+)", RegexOptions.Compiled);

    public string? AdbPath { get; private set; }

    public bool Locate()
    {
        if (!string.IsNullOrWhiteSpace(AdbPath) && File.Exists(AdbPath))
        {
            return true;
        }

        var candidates = new List<string?>
        {
            Environment.GetEnvironmentVariable("ADB"),
            Path.Combine(AppContext.BaseDirectory, "tools", "scrcpy-stable", "scrcpy-win64-v3.3.4", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Oculus", "Support", "oculus-diagnostics", "adb.exe")
        };

        var sdkRoot = Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT")
            ?? Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrWhiteSpace(sdkRoot))
        {
            candidates.Add(Path.Combine(sdkRoot, "platform-tools", "adb.exe"));
        }

        AdbPath = candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
        return AdbPath is not null;
    }

    public async Task<IReadOnlyList<AndroidDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        if (!Locate() || AdbPath is null)
        {
            throw new FileNotFoundException("No se encontró adb.exe. Instala Android Platform Tools o Meta Quest Developer Hub.");
        }

        var output = await RunAsync(["devices", "-l"], TimeSpan.FromSeconds(6), cancellationToken);
        var devices = new List<AndroidDevice>();

        foreach (var line in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*'))
            {
                continue;
            }

            var parts = Regex.Split(line.Trim(), @"\s+");
            if (parts.Length < 2)
            {
                continue;
            }

            var model = ModelPattern.Match(line).Groups["model"].Value;
            devices.Add(new AndroidDevice(parts[0], parts[1], string.IsNullOrWhiteSpace(model) ? null : model, line));
        }

        return devices;
    }

    public async Task<bool> ProbeAsync(AndroidDevice device, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await RunAsync(["-s", device.Serial, "shell", "echo", "STREAMQUEST_USB_OK"],
                TimeSpan.FromSeconds(4), cancellationToken);
            return reply.Trim() == "STREAMQUEST_USB_OK";
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<string> RunAsync(string[] arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(AdbPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("No se pudo iniciar adb.exe.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            var output = await stdout;
            var errors = await stderr;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException((output + errors).Trim());
            }
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("ADB dejó de responder por USB.");
        }
    }
}
