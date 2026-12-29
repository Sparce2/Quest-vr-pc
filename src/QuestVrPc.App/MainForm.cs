using System.Drawing.Drawing2D;
using QuestVrPc.Core;

namespace QuestVrPc.App;

/// <summary>
/// Interface principal em pt-BR, no mesmo visual do QuestVR Android:
/// fundo escuro com gradiente azul/roxo, cartoes arredondados coloridos,
/// botoes grandes e status claro. Sem exigir linha de comando.
/// </summary>
public sealed class MainForm : Form
{
    // Mesma identidade do QuestVR: fundo escuro, azul/roxo de destaque.
    private static readonly Color BgTop = Color.FromArgb(13, 18, 38);
    private static readonly Color BgBottom = Color.FromArgb(28, 16, 52);
    private static readonly Color CardBg = Color.FromArgb(32, 40, 66);
    private static readonly Color AccentBlue = Color.FromArgb(0, 170, 200);
    private static readonly Color AccentPurple = Color.FromArgb(125, 75, 220);
    private static readonly Color AccentGreen = Color.FromArgb(30, 190, 120);
    private static readonly Color AccentOrange = Color.FromArgb(255, 140, 0);
    private static readonly Color TextSoft = Color.FromArgb(190, 200, 225);

    private readonly ServerSettings _settings;
    private readonly QuestVrServer _server;
    private readonly RoundedButton _btnToggle = new();
    private readonly RoundedButton _btnRecenter = new();
    private readonly RoundedButton _btnFlat = new();
    private readonly RoundedButton _btnImmersive = new();
    private readonly RoundedButton[] _profileButtons = { new(), new(), new() };
    private readonly Label _lblStatus = new();
    private readonly Label _lblStats = new();
    private readonly TextBox _txtLog = new();
    private readonly ComboBox _cmbResolution = new();
    private readonly NumericUpDown _numFps = new();
    private readonly NumericUpDown _numQuality = new();
    private readonly NumericUpDown _numSensitivity = new();
    private readonly CheckBox _chkHeadMouse = new();
    private readonly CheckBox _chkWindowOnly = new();
    private readonly CheckBox _chkAudio = new();
    private readonly CheckBox _chkGamepad = new();
    private readonly CheckBox _chkCursor = new();
    private readonly CheckBox _chkApproval = new();
    private readonly RoundedButton _btnForget = new();
    private readonly string _configPath;
    private bool _loading = true;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private string _profile = "";

    public MainForm(ServerSettings settings, string configPath, bool autoStart)
    {
        _settings = settings;
        _configPath = configPath;
        _profile = (settings.Width, settings.Fps, settings.JpegQuality) switch
        {
            (1920, 30, 90) => "quality",
            (1600, 45, 82) => "balanced",
            (1280, 60, 72) => "performance",
            _ => "",
        };
        SuspendLayout();
        // Posições pensadas em 100%; o Windows escala para 125%, 150%...
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
        _server = new QuestVrServer(settings);
        _server.Log += msg => OnUi(() => AppendLog(msg));
        _server.StateChanged += () => OnUi(RefreshStatus);
        _server.ModeChanged += _ => OnUi(RefreshModeButtons);
        _server.SettingsChanged += () => OnUi(Persist);
        _server.Authorize = AskPermission;

        Text = "Quest VR PC — servidor para o QuestVR Android";
        Width = 860;
        Height = Math.Min(880, Screen.PrimaryScreen?.WorkingArea.Height ?? 880);
        MinimumSize = new Size(760, 560);
        Font = new Font("Segoe UI", 10);
        ForeColor = Color.White;
        DoubleBuffered = true;

        var title = new Label
        {
            Text = "QuestVR",
            Font = new Font("Segoe UI", 30, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(28, 18),
            BackColor = Color.Transparent,
        };
        var titlePc = new Label
        {
            Text = "PC",
            Font = new Font("Segoe UI", 30, FontStyle.Bold),
            ForeColor = AccentBlue,
            AutoSize = true,
            Location = new Point(238, 18),
            BackColor = Color.Transparent,
        };
        var subtitle = new Label
        {
            Text = "Jogue os jogos do seu PC no VR One Plus. Tela plana para jogos normais, 360° para Minecraft e afins.",
            AutoSize = true,
            Location = new Point(30, 76),
            ForeColor = TextSoft,
            BackColor = Color.Transparent,
        };
        var accentBar = new Panel
        {
            Location = new Point(30, 104),
            Size = new Size(140, 6),
            BackColor = AccentBlue,
        };

        _lblStatus.Location = new Point(30, 122);
        _lblStatus.AutoSize = true;
        _lblStatus.Font = new Font("Segoe UI", 12, FontStyle.Bold);
        _lblStatus.BackColor = Color.Transparent;

        _btnToggle.Location = new Point(28, 156);
        _btnToggle.Size = new Size(300, 64);
        _btnToggle.Font = new Font("Segoe UI", 15, FontStyle.Bold);
        _btnToggle.Click += (_, _) => ToggleServer();

        _btnRecenter.Text = "🎯 Centralizar visão";
        _btnRecenter.Location = new Point(344, 156);
        _btnRecenter.Size = new Size(260, 64);
        _btnRecenter.Font = new Font("Segoe UI", 13, FontStyle.Bold);
        _btnRecenter.Fill = CardBg;
        _btnRecenter.Click += (_, _) => { _server.Recenter(); AppendLog("Visão centralizada."); };

        // ---- Cartao: modo de exibicao ----
        var modeCard = Card(28, 240, 788, 150, "Modo de exibição");
        _btnFlat.Text = "🖥  Tela plana\nMonitor gigante no VR\nDeath Stranding e jogos normais";
        _btnFlat.Location = new Point(18, 44);
        _btnFlat.Size = new Size(368, 88);
        _btnFlat.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        _btnFlat.Click += (_, _) => SetMode(QuestVrPc.Core.Protocol.ViewModes.Flat);
        _btnImmersive.Text = "🥽  360° Imersivo\nCabeça controla a câmera\nMinecraft e jogos com visão 360°";
        _btnImmersive.Location = new Point(402, 44);
        _btnImmersive.Size = new Size(368, 88);
        _btnImmersive.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        _btnImmersive.Click += (_, _) => SetMode(QuestVrPc.Core.Protocol.ViewModes.Immersive);
        modeCard.Controls.AddRange(new Control[] { _btnFlat, _btnImmersive });

        // ---- Cartao: qualidade ----
        var qualityCard = Card(28, 406, 788, 168, "Qualidade e atraso");
        string[] profileLabels = { "✨ Qualidade\n1920×1080 · 30 FPS", "⚖ Equilibrado\n1600×900 · 45 FPS", "🚀 Desempenho\n1280×720 · 60 FPS" };
        string[] profileKeys = { "quality", "balanced", "performance" };
        for (var i = 0; i < 3; i++)
        {
            var btn = _profileButtons[i];
            btn.Text = profileLabels[i];
            btn.Location = new Point(18 + i * 256, 44);
            btn.Size = new Size(244, 62);
            btn.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            var key = profileKeys[i];
            btn.Click += (_, _) => ApplyProfile(key);
            qualityCard.Controls.Add(btn);
        }
        _cmbResolution.Items.AddRange(new object[]
            { "960 x 540 (leve)", "1280 x 720", "1600 x 900 (recomendado)", "1920 x 1080 (pesado)" });
        _cmbResolution.SelectedIndex = ResolutionIndex();
        _cmbResolution.DropDownStyle = ComboBoxStyle.DropDownList;
        AddRow(qualityCard, "Resolução:", _cmbResolution, 122, 18);
        _numFps.Minimum = 10; _numFps.Maximum = 60; _numFps.Value = _settings.Fps;
        AddRow(qualityCard, "FPS:", _numFps, 122, 300);
        _numQuality.Minimum = 30; _numQuality.Maximum = 95; _numQuality.Value = _settings.JpegQuality;
        AddRow(qualityCard, "Imagem:", _numQuality, 122, 470);
        _numSensitivity.Minimum = 2; _numSensitivity.Maximum = 40;
        _numSensitivity.DecimalPlaces = 1; _numSensitivity.Increment = 0.5M;
        _numSensitivity.Value = (decimal)_settings.Sensitivity;
        AddRow(qualityCard, "Cabeça:", _numSensitivity, 122, 640);

        _chkHeadMouse.Text = "Cabeça move o mouse no modo 360°";
        _chkHeadMouse.Checked = _settings.HeadMouseEnabled;
        _chkHeadMouse.Location = new Point(30, 586);
        _chkHeadMouse.AutoSize = true;
        _chkHeadMouse.BackColor = Color.Transparent;
        _chkWindowOnly.Text = "Capturar só a janela do jogo (primeiro plano)";
        _chkWindowOnly.Location = new Point(430, 586);
        _chkWindowOnly.AutoSize = true;
        _chkWindowOnly.BackColor = Color.Transparent;
        _chkWindowOnly.Checked = _settings.ForegroundWindowOnly;
        Option(_chkAudio, "Som do PC no celular (vale na próxima conexão)", _settings.SendAudio, 30, 616);
        Option(_chkGamepad, "Controle do celular joga no PC", _settings.GamepadEnabled, 430, 616);
        Option(_chkCursor, "Mostrar o ponteiro do mouse", _settings.ShowCursor, 30, 646);
        Option(_chkApproval, "Perguntar antes de um celular novo entrar", _settings.RequireApproval, 430, 646);
        _btnForget.Text = "Esquecer celulares";
        _btnForget.Location = new Point(620, 156);
        _btnForget.Size = new Size(196, 64);
        _btnForget.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        _btnForget.Click += (_, _) =>
        {
            lock (_settings.TrustedDevices) _settings.TrustedDevices.Clear();
            Persist();
            AppendLog("Celulares autorizados apagados: o próximo vai pedir permissão.");
        };

        _lblStats.Location = new Point(30, 682);
        _lblStats.AutoSize = true;
        _lblStats.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        _lblStats.ForeColor = Color.FromArgb(140, 230, 255);
        _lblStats.BackColor = Color.Transparent;

        _txtLog.Location = new Point(28, 712);
        _txtLog.Size = new Size(788, 100);
        _txtLog.Multiline = true;
        _txtLog.ReadOnly = true;
        _txtLog.ScrollBars = ScrollBars.Vertical;
        _txtLog.BorderStyle = BorderStyle.None;
        _txtLog.BackColor = Color.FromArgb(14, 18, 34);
        _txtLog.ForeColor = Color.FromArgb(170, 185, 215);
        _txtLog.Font = new Font("Segoe UI", 9);

        Controls.AddRange(new Control[]
        {
            title, titlePc, subtitle, accentBar, _lblStatus, _btnToggle, _btnRecenter,
            modeCard, qualityCard, _chkHeadMouse, _chkWindowOnly, _chkAudio, _chkGamepad,
            _chkCursor, _chkApproval, _btnForget, _lblStats, _txtLog,
        });

        foreach (Control c in new Control[] { _cmbResolution, _numFps, _numQuality, _numSensitivity,
                     _chkHeadMouse, _chkWindowOnly, _chkAudio, _chkGamepad, _chkCursor, _chkApproval })
        {
            c.TextChanged += (_, _) => ReadSettings();
            if (c is CheckBox chk) chk.CheckedChanged += (_, _) => ReadSettings();
            if (c is NumericUpDown num) num.ValueChanged += (_, _) => ReadSettings();
        }

        _timer.Tick += (_, _) => RefreshStats();
        _timer.Start();
        RefreshStatus();
        RefreshModeButtons();
        RefreshProfileButtons();
        ResumeLayout(false);
        PerformLayout();
        _loading = false;
        AppendLog("Pronto. Clique em Ligar servidor e abra a aba PC no QuestVR (mesma rede).");
        AppendLog("Dica anti-atraso: cabo USB (tethering) ou Wi-Fi 5 GHz perto do roteador, PC no cabo de rede.");
        // Só depois da janela existir, senão os avisos do servidor quebram.
        if (autoStart) Shown += (_, _) => ToggleServer();
    }

    private void Option(CheckBox box, string text, bool value, int x, int y)
    {
        box.Text = text;
        box.Checked = value;
        box.Location = new Point(x, y);
        box.AutoSize = true;
        box.BackColor = Color.Transparent;
    }

    private void OnUi(Action action)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { /* janela fechando */ }
    }

    private Task<bool> AskPermission(string device)
    {
        var answer = new TaskCompletionSource<bool>();
        if (!IsHandleCreated || IsDisposed) return Task.FromResult(false);
        BeginInvoke(() =>
        {
            Activate();
            var result = MessageBox.Show(this,
                $"O celular \"{device}\" quer ver sua tela e controlar o mouse e o teclado.\n\n" +
                "Só aceite se for o seu celular.",
                "Permitir conexão?", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            answer.TrySetResult(result == DialogResult.Yes);
        });
        return answer.Task;
    }

    private void Persist() => _settings.Save(_configPath);

    private int ResolutionIndex() => _settings.Width switch { 960 => 0, 1280 => 1, 1920 => 3, _ => 2 };

    protected override void OnPaint(PaintEventArgs e)
    {
        using var brush = new LinearGradientBrush(ClientRectangle, BgTop, BgBottom, 60f);
        e.Graphics.FillRectangle(brush, ClientRectangle);
        base.OnPaint(e);
    }

    private static Panel Card(int x, int y, int w, int h, string title)
    {
        var card = new Panel
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            BackColor = Color.Transparent,
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(new Rectangle(0, 0, card.Width - 1, card.Height - 1), 22);
            using var fill = new SolidBrush(Color.FromArgb(210, CardBg));
            e.Graphics.FillPath(fill, path);
            using var pen = new Pen(Color.FromArgb(70, 255, 255, 255));
            e.Graphics.DrawPath(pen, path);
            using var font = new Font("Segoe UI", 13, FontStyle.Bold);
            e.Graphics.DrawString(title, font, Brushes.White, 18, 10);
        };
        return card;
    }

    internal static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void AddRow(Control parent, string label, Control control, int y, int x)
    {
        parent.Controls.Add(new Label
        {
            Text = label, Location = new Point(x, y + 3), AutoSize = true,
            ForeColor = TextSoft, BackColor = Color.Transparent,
        });
        control.Location = new Point(x + 92, y);
        control.Width = label == "Resolução:" ? 180 : 64;
        parent.Controls.Add(control);
    }

    private void SetMode(string mode)
    {
        _server.SetMode(mode);
        RefreshModeButtons();
        Persist();
    }

    private void RefreshModeButtons()
    {
        var flat = _settings.Mode == QuestVrPc.Core.Protocol.ViewModes.Flat;
        _btnFlat.Fill = flat ? AccentBlue : CardBg;
        _btnImmersive.Fill = flat ? CardBg : AccentPurple;
        _btnFlat.Invalidate();
        _btnImmersive.Invalidate();
    }

    private void ApplyProfile(string profile)
    {
        _profile = profile;
        _settings.ApplyProfile(profile);
        var (fps, quality) = (_settings.Fps, _settings.JpegQuality);
        _loading = true; // cada campo alterado releria os outros ainda antigos
        _cmbResolution.SelectedIndex = ResolutionIndex();
        _numFps.Value = fps;
        _numQuality.Value = quality;
        _loading = false;
        ReadSettings();
        RefreshProfileButtons();
        AppendLog($"Perfil aplicado: {profile} ({_settings.Width}x{_settings.Height}, {_settings.Fps} FPS, qualidade {_settings.JpegQuality}).");
    }

    private void RefreshProfileButtons()
    {
        string[] keys = { "quality", "balanced", "performance" };
        for (var i = 0; i < 3; i++)
        {
            _profileButtons[i].Fill = keys[i] == _profile ? AccentGreen : CardBg;
            _profileButtons[i].Invalidate();
        }
    }

    private void ReadSettings()
    {
        if (_loading) return;
        (_settings.Width, _settings.Height) = _cmbResolution.SelectedIndex switch
        {
            0 => (960, 540),
            1 => (1280, 720),
            3 => (1920, 1080),
            _ => (1600, 900),
        };
        _settings.Fps = (int)_numFps.Value;
        _settings.JpegQuality = (int)_numQuality.Value;
        _settings.Sensitivity = (double)_numSensitivity.Value;
        _settings.HeadMouseEnabled = _chkHeadMouse.Checked;
        _settings.ForegroundWindowOnly = _chkWindowOnly.Checked;
        _settings.SendAudio = _chkAudio.Checked;
        _settings.GamepadEnabled = _chkGamepad.Checked;
        _settings.ShowCursor = _chkCursor.Checked;
        _settings.RequireApproval = _chkApproval.Checked;
        _server.ApplySettings();
        Persist();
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
        _btnToggle.Fill = _server.Running ? Color.FromArgb(190, 50, 45) : AccentOrange;
        _btnToggle.Invalidate();
        _lblStatus.ForeColor = _server.ConnectedDevice is not null
            ? Color.FromArgb(90, 230, 150) : Color.White;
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
            $"{_server.Stats.MegabitsPerSecond(now):0.0} Mb/s · " +
            (ping >= 0 ? $"ping: {ping} ms · " : "ping: — · ") +
            $"descartados: {_server.Stats.FramesDropped} · " +
            $"cabeça: {_server.Stats.PosesReceived} poses";
    }

    private void AppendLog(string message)
    {
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        Persist();
        _server.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>Botao arredondado no estilo dos cartoes do QuestVR.</summary>
    private sealed class RoundedButton : Button
    {
        public Color Fill { get; set; } = CardBg;

        public RoundedButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            ForeColor = Color.White;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), 18);
            using var brush = new LinearGradientBrush(
                new Rectangle(0, 0, Width, Height),
                ControlPaint.Light(Fill, 0.25f), Fill, 90f);
            e.Graphics.FillPath(brush, path);
            using var pen = new Pen(Color.FromArgb(80, 255, 255, 255));
            e.Graphics.DrawPath(pen, path);
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle(8, 4, Width - 16, Height - 8), ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak);
        }
    }
}
