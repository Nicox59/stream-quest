using System.Diagnostics;

namespace StreamQuest;

internal sealed class MainForm : Form
{
    private readonly AdbService _adb = new();
    private readonly ScrcpyService _scrcpy;
    private readonly bool _directView;
    private readonly QuestWebCastService _webCast = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly ComboBox _devicePicker = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _connectionValue = new();
    private readonly Label _engineValue = new();
    private readonly Label _hint = new();
    private readonly Button _refreshButton = new();
    private readonly Button _streamButton = new();
    private readonly Button _installButton = new();
    private readonly CheckBox _fullScreen = new();
    private readonly CheckBox _singleEye = new();
    private readonly TextBox _log = new();
    private IReadOnlyList<AndroidDevice> _devices = Array.Empty<AndroidDevice>();
    private Process? _streamProcess;
    private bool _busy;
    private string? _webSessionSerial;

    public MainForm(bool directView)
    {
        _directView = directView;
        _scrcpy = new ScrcpyService(_adb);
        Text = directView ? "Stream Quest - Visor directo" : "Stream Quest";
        ClientSize = new Size(820, 555);
        MinimumSize = new Size(700, 515);
        BackColor = Color.FromArgb(13, 17, 27);
        ForeColor = Color.FromArgb(238, 241, 247);
        Font = new Font("Segoe UI", 10F);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        Shown += async (_, _) => await RefreshAsync();
        FormClosed += (_, _) =>
        {
            _closing.Cancel();
            _webCast.Dispose();
            StopStream();
        };
    }

    private void BuildLayout()
    {
        var title = new Label
        {
            Text = "Stream Quest",
            Font = new Font("Segoe UI Semibold", 25F),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(34, 28)
        };
        var subtitle = new Label
        {
            Text = _directView ? "Visor directo por USB" : "Quest Web Cast por USB",
            AutoSize = true,
            ForeColor = Color.FromArgb(155, 166, 188),
            Location = new Point(37, 73)
        };
        Controls.AddRange([title, subtitle]);

        var connectionCard = MakeCard("QUEST POR USB", new Point(34, 116), new Size(364, 106));
        _connectionValue.Text = "Buscando headset…";
        StyleCardValue(_connectionValue, connectionCard);
        connectionCard.Controls.Add(_connectionValue);

        var engineCard = MakeCard(_directView ? "MOTOR DE VIDEO" : "PANEL WEB", new Point(422, 116), new Size(364, 106));
        _engineValue.Text = _directView ? "Comprobando scrcpy…" : "Comprobando el conector…";
        StyleCardValue(_engineValue, engineCard);
        engineCard.Controls.Add(_engineValue);
        Controls.AddRange([connectionCard, engineCard]);

        var pickerLabel = new Label
        {
            Text = "Dispositivo",
            AutoSize = true,
            ForeColor = Color.FromArgb(179, 188, 205),
            Location = new Point(37, 250)
        };
        _devicePicker.Location = new Point(34, 274);
        _devicePicker.Size = new Size(448, 32);
        _devicePicker.BackColor = Color.FromArgb(31, 39, 57);
        _devicePicker.ForeColor = Color.White;
        _devicePicker.SelectedIndexChanged += (_, _) => UpdateControls();
        Controls.AddRange([pickerLabel, _devicePicker]);

        _refreshButton.Text = "Actualizar";
        _refreshButton.Location = new Point(500, 272);
        _refreshButton.Size = new Size(132, 36);
        StyleSecondaryButton(_refreshButton);
        _refreshButton.Click += async (_, _) => await RefreshAsync();

        _streamButton.Text = _directView ? "Abrir visor directo" : "Mostrar por USB";
        _streamButton.Enabled = false;
        _streamButton.Location = new Point(646, 272);
        _streamButton.Size = new Size(140, 36);
        _streamButton.BackColor = Color.FromArgb(73, 94, 224);
        _streamButton.ForeColor = Color.White;
        _streamButton.FlatStyle = FlatStyle.Flat;
        _streamButton.FlatAppearance.BorderSize = 0;
        _streamButton.Click += async (_, _) =>
        {
            if (_directView) StartStream();
            else await StartWebCastAsync();
        };
        Controls.AddRange([_refreshButton, _streamButton]);

        _fullScreen.Text = "Abrir el visor a pantalla completa";
        _fullScreen.AutoSize = true;
        _fullScreen.Checked = false;
        _fullScreen.ForeColor = Color.FromArgb(189, 198, 216);
        _fullScreen.Location = new Point(34, 325);
        _fullScreen.Visible = _directView;
        Controls.Add(_fullScreen);

        _singleEye.Text = "Vista unificada para monitor (ojo izquierdo)";
        _singleEye.AutoSize = true;
        _singleEye.Checked = true;
        _singleEye.ForeColor = Color.FromArgb(189, 198, 216);
        _singleEye.Location = new Point(34, 354);
        _singleEye.Visible = _directView;
        Controls.Add(_singleEye);

        _hint.Text = _directView
            ? "Mantén puesto y activo el Quest mientras usas el visor directo."
            : "Pulsa Mostrar por USB y confirma compartir la pantalla dentro del Quest.";
        _hint.Size = new Size(752, 50);
        _hint.ForeColor = Color.FromArgb(128, 215, 182);
        _hint.Location = new Point(34, _directView ? 385 : 329);
        Controls.Add(_hint);

        _installButton.Text = "Instalar motor de video";
        _installButton.Location = new Point(590, 376);
        _installButton.Size = new Size(196, 33);
        StyleSecondaryButton(_installButton);
        _installButton.Click += (_, _) => InstallEngine();
        _installButton.Visible = false;
        Controls.Add(_installButton);

        _log.ReadOnly = true;
        _log.Multiline = true;
        _log.BorderStyle = BorderStyle.FixedSingle;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.BackColor = Color.FromArgb(18, 24, 36);
        _log.ForeColor = Color.FromArgb(171, 188, 216);
        _log.Font = new Font("Cascadia Mono", 8.8F);
        _log.Location = new Point(34, 425);
        _log.Size = new Size(752, 92);
        Controls.Add(_log);
    }

    private static Panel MakeCard(string caption, Point location, Size size)
    {
        var card = new Panel { Location = location, Size = size, BackColor = Color.FromArgb(25, 32, 47) };
        var label = new Label
        {
            Text = caption,
            AutoSize = true,
            Location = new Point(17, 15),
            Font = new Font("Segoe UI Semibold", 8F),
            ForeColor = Color.FromArgb(128, 144, 174)
        };
        card.Controls.Add(label);
        return card;
    }

    private static void StyleCardValue(Label value, Control parent)
    {
        value.AutoSize = false;
        value.Size = new Size(parent.Width - 34, 45);
        value.Location = new Point(17, 45);
        value.Font = new Font("Segoe UI Semibold", 12F);
        value.ForeColor = Color.FromArgb(238, 241, 247);
    }

    private static void StyleSecondaryButton(Button button)
    {
        button.BackColor = Color.FromArgb(39, 49, 71);
        button.ForeColor = Color.FromArgb(227, 233, 244);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Color.FromArgb(65, 77, 105);
    }

    private async Task RefreshAsync()
    {
        ToggleBusy(true);
        try
        {
            _devices = await _adb.GetDevicesAsync(_closing.Token);
            if (IsDisposed) return;
            _devicePicker.Items.Clear();
            _devicePicker.Items.AddRange(_devices.Cast<object>().ToArray());
            if (_devicePicker.Items.Count > 0)
            {
                int readyIndex = Array.FindIndex(_devices.ToArray(), device => device.IsReady);
                _devicePicker.SelectedIndex = Math.Max(0, readyIndex);
            }

            var ready = _devices.FirstOrDefault(device => device.IsReady);
            bool responds = ready is not null && (_directView || await _adb.ProbeAsync(ready, _closing.Token));
            if (IsDisposed) return;

            string status;
            string detail;
            if (responds)
            {
                status = $"{ready!.Model?.Replace('_', ' ') ?? "Quest"} conectado";
                detail = _directView ? "Quest autorizado." : "USB verificado. Pulsa Mostrar por USB para abrir Quest Web Cast.";
            }
            else if (ready is not null || _devices.Any(device => device.State == "offline"))
            {
                status = "USB detectado, sin respuesta";
                detail = "Mantén el Quest activo, reconecta el cable USB y pulsa Actualizar.";
            }
            else if (_devices.Any(device => device.State == "unauthorized"))
            {
                status = "Autorización USB pendiente";
                detail = "En el Quest, acepta el aviso «¿Permitir depuración USB?» y pulsa Actualizar.";
            }
            else
            {
                status = "Quest sin detectar por USB";
                detail = "Conecta el Quest con un cable de datos y pulsa Actualizar.";
            }
            _connectionValue.Text = status;
            _connectionValue.ForeColor = responds ? Color.FromArgb(128, 225, 179) : Color.FromArgb(255, 193, 99);
            WriteLog(detail);
            if (!_directView) _hint.Text = detail;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (IsDisposed) return;
            _devices = Array.Empty<AndroidDevice>();
            _connectionValue.Text = "ADB no disponible";
            _connectionValue.ForeColor = Color.FromArgb(255, 135, 139);
            WriteLog(exception.Message);
        }
        finally
        {
            if (!IsDisposed)
            {
                bool available = _directView ? _scrcpy.Locate() is not null : _webCast.IsAvailable;
                _engineValue.Text = available ? "Listo para transmitir" : "Instalación pendiente";
                _engineValue.ForeColor = available ? Color.FromArgb(128, 225, 179) : Color.FromArgb(255, 193, 99);
                _installButton.Visible = _directView && !available;
                ToggleBusy(false);
            }
        }
    }

    private async Task StartWebCastAsync()
    {
        if (_devicePicker.SelectedItem is not AndroidDevice { IsReady: true } device) return;

        ToggleBusy(true);
        _engineValue.Text = "Preparando conexión USB…";
        _hint.Text = "Abriendo Quest Web Cast en las gafas.";
        WriteLog("Preparando Quest Web Cast.");

        try
        {
            var cancellationToken = _closing.Token;
            if (_webSessionSerial == device.Serial && await _webCast.IsReadyAsync(cancellationToken))
            {
                QuestWebCastService.OpenPanel();
                _engineValue.Text = "Captura activa";
                _hint.Text = "Quest Web Cast está abierto en el navegador.";
                return;
            }

            _webSessionSerial = null;
            bool alreadyStreaming = await _webCast.IsReadyAsync(cancellationToken);
            string result = await _webCast.StartAsync(device.Serial, cancellationToken);
            if (!string.IsNullOrWhiteSpace(result)) WriteLog(result);
            _engineValue.Text = "Esperando la captura en el Quest";
            _hint.Text = "Dentro del Quest, pulsa Iniciar vista web por USB y confirma compartir la pantalla.";

            if (await _webCast.WaitUntilReadyAsync(cancellationToken))
            {
                if (alreadyStreaming) QuestWebCastService.OpenPanel();
                _webSessionSerial = device.Serial;
                _engineValue.Text = "Captura activa";
                _hint.Text = "Quest Web Cast está listo en el navegador.";
            }
            else
            {
                _hint.Text = "Confirma la captura en las gafas. El panel se abrirá cuando llegue la imagen.";
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (IsDisposed) return;
            _engineValue.Text = "No se pudo iniciar el panel";
            _hint.Text = "Revisa el detalle de la conexión en el registro.";
            WriteLog(exception.Message);
        }
        finally
        {
            if (!IsDisposed) ToggleBusy(false);
        }
    }

    private void StartStream()
    {
        if (_devicePicker.SelectedItem is not AndroidDevice device)
        {
            WriteLog("Selecciona un Quest autorizado.");
            return;
        }

        try
        {
            if (_streamProcess is { HasExited: false })
            {
                _streamProcess.StartInfo.WindowStyle = ProcessWindowStyle.Normal;
                _streamProcess.Refresh();
                WriteLog("El visor ya está abierto.");
                return;
            }

            _streamProcess = _scrcpy.Start(device, _fullScreen.Checked, _singleEye.Checked);
            _streamProcess.EnableRaisingEvents = true;
            _streamProcess.Exited += (_, _) => BeginInvoke(() => WriteLog("Visor cerrado."));
            WriteLog("Visor iniciado. Para detenerlo, cierra la ventana de imagen.");
            UpdateControls();
        }
        catch (Exception exception)
        {
            WriteLog(exception.Message);
            MessageBox.Show(this, exception.Message, "No se pudo iniciar la transmisión", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void InstallEngine()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "scripts", "install-scrcpy.ps1");
        if (!File.Exists(script))
        {
            MessageBox.Show(this, "No se encontró el instalador de scrcpy.", "Stream Quest", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Process.Start(new ProcessStartInfo("powershell.exe", $"-ExecutionPolicy Bypass -File \"{script}\"")
        {
            UseShellExecute = true,
            WorkingDirectory = AppContext.BaseDirectory
        });
        WriteLog("Instalador abierto. Al terminar, pulsa Actualizar.");
    }

    private void StopStream()
    {
        if (_streamProcess is { HasExited: false })
        {
            _streamProcess.CloseMainWindow();
        }
    }

    private void UpdateControls()
    {
        bool available = _directView ? _scrcpy.Locate() is not null : _webCast.IsAvailable;
        var device = _devicePicker.SelectedItem as AndroidDevice;
        if (!_directView)
        {
            _streamButton.Text = device is not null && device.Serial == _webSessionSerial
                ? "Abrir panel"
                : "Mostrar por USB";
        }
        var canStream = !_busy && device is { IsReady: true } && available;
        _streamButton.Enabled = canStream;
    }

    private void ToggleBusy(bool busy)
    {
        _busy = busy;
        _refreshButton.Enabled = !busy;
        _devicePicker.Enabled = !busy;
        UpdateControls();
    }

    private void WriteLog(string message)
    {
        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }
}
