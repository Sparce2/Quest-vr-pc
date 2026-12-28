namespace QuestVrPc.App;

/// <summary>Interface principal, em pt-BR, sem exigir linha de comando.</summary>
public sealed class MainForm : Form
{
    private readonly ServerSettings _settings;
    private readonly QuestVrServer _server;
    private readonly Button _btnToggle = new();
    private readonly Button _btnRecenter = new();
    private readonly Label _lblStatus = new();
    private readonly Label _lblStats = new();
    private readonly TextBox _txtLog = new();
    private readonly ComboBox _cmbResolution = new();
    private readonly NumericUpDown _numFps = new();
    private readonly NumericUpDown _numQuality = new();
    private readonly NumericUpDown _numSensitivity = new();
    private readonly CheckBox _chkHeadMouse = new();
    private readonly CheckBox _chkWindowOnly = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };

    public MainForm(ServerSettings settings, bool autoStart)
    {
        _settings = settings;
        _server = new QuestVrServer(settings);
        _server.Log += msg => BeginInvoke(() => AppendLog(msg));
        _server.StateChanged += () => BeginInvoke(RefreshStatus);

        Text = "Quest VR PC — servidor para o QuestVR Android";
        Width = 760;
        Height = 620;
        MinimumSize = new Size(640, 520);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(16, 20, 30);
        ForeColor = Color.White;

        var title = new Label
        {
            Text = "🥽 Quest VR PC",
            Font = new Font("Segoe UI", 22, FontStyle.Bold),
            ForeColor = Color.FromArgb(255, 176, 32),
            AutoSize = true,
            Location = new Point(20, 14),
        };
        var subtitle = new Label
        {
            Text = "Transmita o jogo do PC para o celular no VR One Plus e olhe ao redor com a cabeça.",
            AutoSize = true,
            Location = new Point(22, 58),
            ForeColor = Color.FromArgb(190, 200, 220),
        };

        _lblStatus.Location = new Point(22, 92);
        _lblStatus.AutoSize = true;
        _lblStatus.Font = new Font("Segoe UI", 11, FontStyle.Bold);

        _btnToggle.Location = new Point(20, 124);
        _btnToggle.Size = new Size(220, 52);
        _btnToggle.Font = new Font("Segoe UI", 13, FontStyle.Bold);
        _btnToggle.Click += (_, _) => ToggleServer();

        _btnRecenter.Text = "🎯 Centralizar visão";
        _btnRecenter.Location = new Point(252, 124);
        _btnRecenter.Size = new Size(220, 52);
        _btnRecenter.Click += (_, _) => { _server.Recenter(); AppendLog("Visão centralizada."); };

        var panel = new GroupBox
        {
            Text = "Qualidade e controles",
            Location = new Point(20, 196),
            Size = new Size(700, 150),
            ForeColor = Color.White,
        };

        _cmbResolution.Items.AddRange(new object[] { "960 x 540 (leve)", "1280 x 720 (recomendado)", "1600 x 900", "1920 x 1080 (pesado)" });
        _cmbResolution.SelectedIndex = 1;
        _cmbResolution.DropDownStyle = ComboBoxStyle.DropDownList;
        AddRow(panel, "Resolução do vídeo:", _cmbResolution, 28);

        _numFps.Minimum = 10; _numFps.Maximum = 60; _numFps.Value = _settings.Fps;
        AddRow(panel, "Quadros por segundo (FPS):", _numFps, 62);

        _numQuality.Minimum = 30; _numQuality.Maximum = 95; _numQuality.Value = _settings.JpegQuality;
        AddRow(panel, "Qualidade da imagem (30–95):", _numQuality, 96);

        _numSensitivity.Minimum = 2; _numSensitivity.Maximum = 40;
        _numSensitivity.DecimalPlaces = 1; _numSensitivity.Increment = 0.5M;
        _numSensitivity.Value = (decimal)_settings.Sensitivity;
        _numSensitivity.Location = new Point(430, 28);
        _numSensitivity.Width = 90;
        panel.Controls.Add(new Label { Text = "Sensibilidade da cabeça:", Location = new Point(430, 8), AutoSize = true });
        panel.Controls.Add(_numSensitivity);

        _chkHeadMouse.Text = "Cabeça move o mouse (olhar ao redor no jogo)";
        _chkHeadMouse.Checked = true;
        _chkHeadMouse.Location = new Point(430, 66);
        _chkHeadMouse.AutoSize = true;
        panel.Controls.Add(_chkHeadMouse);

        _chkWindowOnly.Text = "Capturar só a janela do jogo (primeiro plano)";
        _chkWindowOnly.Location = new Point(430, 96);
        _chkWindowOnly.AutoSize = true;
        panel.Controls.Add(_chkWindowOnly);

        _lblStats.Location = new Point(22, 360);
        _lblStats.AutoSize = true;
        _lblStats.ForeColor = Color.FromArgb(140, 230, 255);

        _txtLog.Location = new Point(20, 392);
        _txtLog.Size = new Size(700, 160);
        _txtLog.Multiline = true;
        _txtLog.ReadOnly = true;
        _txtLog.ScrollBars = ScrollBars.Vertical;
        _txtLog.BackColor = Color.FromArgb(10, 13, 20);
        _txtLog.ForeColor = Color.FromArgb(200, 215, 235);
        _txtLog.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;

        Controls.AddRange(new Control[] { title, subtitle, _lblStatus, _btnToggle, _btnRecenter, panel, _lblStats, _txtLog });

        foreach (Control c in new Control[] { _cmbResolution, _numFps, _numQuality, _numSensitivity, _chkHeadMouse, _chkWindowOnly })
        {
            c.TextChanged += (_, _) => ReadSettings();
            if (c is CheckBox chk) chk.CheckedChanged += (_, _) => ReadSettings();
            if (c is NumericUpDown num) num.ValueChanged += (_, _) => ReadSettings();
        }

        _timer.Tick += (_, _) => RefreshStats();
        _timer.Start();
        RefreshStatus();
        AppendLog("Pronto. Clique em Ligar servidor e abra o QuestVR no celular (mesma rede Wi-Fi).");
        if (autoStart) ToggleServer();
    }

    private static void AddRow(Control parent, string label, Control control, int y)
    {
        parent.Controls.Add(new Label { Text = label, Location = new Point(16, y + 3), AutoSize = true });
        control.Location = new Point(230, y);
        control.Width = 180;
        parent.Controls.Add(control);
    }

    private void ReadSettings()
    {
        (_settings.Width, _settings.Height) = _cmbResolution.SelectedIndex switch
        {
            0 => (960, 540),
            2 => (1600, 900),
            3 => (1920, 1080),
            _ => (1280, 720),
        };
        _settings.Fps = (int)_numFps.Value;
        _settings.JpegQuality = (int)_numQuality.Value;
        _settings.Sensitivity = (double)_numSensitivity.Value;
        _settings.HeadMouseEnabled = _chkHeadMouse.Checked;
        _settings.ForegroundWindowOnly = _chkWindowOnly.Checked;
        _server.ApplySettings();
    }

    private void ToggleServer()
    {
        ReadSettings();
        try
        {
            if (_server.Running) _server.Stop();
            else _server.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Não consegui ligar o servidor:\n{ex.Message}\n\n" +
                            "Se a porta estiver ocupada, feche o outro programa ou reinicie o PC.",
                "Quest VR PC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        _btnToggle.Text = _server.Running ? "⏹ Parar servidor" : "▶ Ligar servidor";
        _btnToggle.BackColor = _server.Running ? Color.FromArgb(190, 50, 45) : Color.FromArgb(255, 140, 0);
        _btnToggle.ForeColor = Color.White;
        _lblStatus.Text = !_server.Running
            ? "Status: desligado"
            : _server.ConnectedDevice is null
                ? $"Status: aguardando o celular na porta {_settings.TcpPort}…"
                : $"Status: conectado — {_server.ConnectedDevice} ✅";
    }

    private void RefreshStats()
    {
        if (!_server.Running) { _lblStats.Text = ""; return; }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ping = _server.Stats.LastPingMs;
        _lblStats.Text =
            $"Vídeo: {_server.Stats.FramesPerSecond(now):0} FPS · " +
            $"enviado: {_server.Stats.BytesSent / 1048576.0:0.0} MB · " +
            $"cabeça: {_server.Stats.PosesReceived} poses · " +
            (ping >= 0 ? $"ping: {ping} ms" : "ping: —");
    }

    private void AppendLog(string message)
    {
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _server.Dispose();
        base.OnFormClosed(e);
    }
}
