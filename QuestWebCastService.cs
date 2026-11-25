using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;

namespace StreamQuest;

internal sealed class QuestWebCastService : IDisposable
{
    private const string PanelAddress = "http://127.0.0.1:27184/";
    private readonly string _launcher = Path.Combine(AppContext.BaseDirectory, "scripts", "start-quest-web-cast.ps1");
    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(2)
    };

    internal bool IsAvailable => File.Exists(_launcher);

    internal async Task<string> StartAsync(string serial, CancellationToken cancellationToken)
    {
        var powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", _launcher, "-Serial", serial, "-Gui" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo abrir el conector USB.");
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(TimeSpan.FromSeconds(40));
        var output = process.StandardOutput.ReadToEndAsync(startup.Token);
        var error = process.StandardError.ReadToEndAsync(startup.Token);
        try
        {
            await process.WaitForExitAsync(startup.Token);
            string result = (await output).Trim();
            string details = (await error).Trim();
            if (process.ExitCode != 0)
            {
                string message = string.IsNullOrEmpty(details) ? result : details;
                throw new InvalidOperationException(string.IsNullOrEmpty(message) ? "El conector USB terminó con un error." : message);
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process exited before it could be stopped.
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("El Quest no respondió por USB. Mantén las gafas activas, revisa el cable y pulsa Actualizar.");
        }
    }

    internal async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            string page = await _http.GetStringAsync(PanelAddress, cancellationToken);
            return page.Contains("<title>Quest Web Cast</title>", StringComparison.Ordinal);
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    internal async Task<bool> WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(45))
        {
            if (await IsReadyAsync(cancellationToken)) return true;
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
        return false;
    }

    internal static void OpenPanel() =>
        Process.Start(new ProcessStartInfo(PanelAddress) { UseShellExecute = true });

    public void Dispose() => _http.Dispose();
}
