namespace DCSNavLink.Server;

/// <summary>Password, server name, ports and hook status. Built in code (no designer files).</summary>
public sealed class SettingsForm : Form
{
    readonly AppSettings _s;
    readonly TextBox _pw1 = new() { UseSystemPasswordChar = true, Width = 260 };
    readonly TextBox _pw2 = new() { UseSystemPasswordChar = true, Width = 260 };
    readonly TextBox _name = new() { Width = 260 };
    readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535, Width = 100 };
    readonly NumericUpDown _hz = new() { Minimum = 1, Maximum = 10, Width = 100 };
    readonly TextBox _extra = new() { Width = 260, PlaceholderText = @"optional: D:\Other\Saved Games\DCS" };
    readonly TextBox _dataDir = new() { Width = 260 };
    readonly Label _hook = new() { AutoSize = true, MaximumSize = new Size(380, 0) };

    public SettingsForm(AppSettings s, IReadOnlyList<string> addresses)
    {
        _s = s;
        Text = "DCSNavLink settings";
        Icon = TrayApp.WindowIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        _name.Text = s.ServerName;
        _port.Value = s.TcpPort;
        _hz.Value = Math.Clamp(s.CameraHz, 1, 10);
        _extra.Text = string.Join(";", s.ExtraSavedGamesDirs);
        _dataDir.Text = s.DataDir;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) });
            grid.Controls.Add(c);
        }
        var info = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            Text = (s.HasPassword ? "A password is set. Leave both fields empty to keep it." : "Set the shared password the tablet will use.")
                   + Environment.NewLine + "This PC: " + (addresses.Count > 0 ? string.Join(", ", addresses) : "no network") + $"  (TCP {s.TcpPort})",
        };
        grid.Controls.Add(info);
        grid.SetColumnSpan(info, 2);
        Row("Password", _pw1);
        Row("Repeat password", _pw2);
        Row("PC name shown on tablet", _name);
        Row("Tablet TCP port", _port);
        Row("Capture rate (Hz)", _hz);
        Row("Extra Saved Games dirs", _extra);

        // data folder for files saved from the tablet (choose a OneDrive / Synology Drive folder to sync them)
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog
            {
                UseDescriptionForTitle = true, ShowNewFolderButton = true,
                Description = "Folder for waypoint / flight-plan files (e.g. inside OneDrive or Synology Drive)",
                InitialDirectory = Directory.Exists(_dataDir.Text) ? _dataDir.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            if (d.ShowDialog(this) == DialogResult.OK) _dataDir.Text = d.SelectedPath;
        };
        var open = new Button { Text = "Open", AutoSize = true };
        open.Click += (_, _) =>
        {
            if (Directory.Exists(_dataDir.Text))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_dataDir.Text) { UseShellExecute = true });
        };
        var dataRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        dataRow.Controls.AddRange(new Control[] { _dataDir, browse, open });
        Row("Plan files folder", dataRow);
        var dataHint = new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText,
            Text = "Tablets save and open waypoint / flight-plan files here. Pick a folder inside OneDrive, Synology Drive, Dropbox… to sync them to other PCs.",
        };
        grid.Controls.Add(dataHint);
        grid.SetColumnSpan(dataHint, 2);

        var install = new Button { Text = "Install / update DCS hook", AutoSize = true };
        install.Click += (_, _) => { Save(false); MessageBox.Show(HookInstaller.Install(_s), "DCSNavLink"); RefreshHook(); };
        var uninstall = new Button { Text = "Remove hook", AutoSize = true };
        uninstall.Click += (_, _) => { MessageBox.Show(HookInstaller.Uninstall(_s), "DCSNavLink"); RefreshHook(); };
        var hookRow = new FlowLayoutPanel { AutoSize = true };
        hookRow.Controls.AddRange(new Control[] { install, uninstall });
        grid.Controls.Add(_hook);
        grid.SetColumnSpan(_hook, 2);
        grid.Controls.Add(hookRow);
        grid.SetColumnSpan(hookRow, 2);

        var ok = new Button { Text = "Save", AutoSize = true };
        ok.Click += (_, _) => { if (Save(true)) Close(); };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;
        RefreshHook();
    }

    void RefreshHook()
    {
        var dirs = HookInstaller.FindSavedGames(_s);
        _hook.Text = dirs.Count == 0
            ? "No DCS Saved Games folder found."
            : string.Join(Environment.NewLine, dirs.Select(d => (HookInstaller.IsInstalled(d) ? "[installed] " : "[not installed] ") + d));
    }

    bool Save(bool requirePassword)
    {
        if (_pw1.Text.Length > 0 || _pw2.Text.Length > 0)
        {
            if (_pw1.Text != _pw2.Text) { MessageBox.Show("Passwords do not match."); return false; }
            if (_pw1.Text.Length < 6) { MessageBox.Show("Use at least 6 characters."); return false; }
            _s.SetPassword(_pw1.Text);
            _pw1.Clear();
            _pw2.Clear();
        }
        else if (requirePassword && !_s.HasPassword) { MessageBox.Show("Please set a password."); return false; }

        bool portChanged = _s.TcpPort != (int)_port.Value;
        _s.ServerName = string.IsNullOrWhiteSpace(_name.Text) ? Environment.MachineName : _name.Text.Trim();
        _s.TcpPort = (int)_port.Value;
        _s.CameraHz = (int)_hz.Value;
        _s.ExtraSavedGamesDirs = _extra.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        string dataDir = string.IsNullOrWhiteSpace(_dataDir.Text) ? AppSettings.DefaultDataDir : Path.GetFullPath(_dataDir.Text.Trim());
        if (Core.Storage.NavFileStore.CheckWritable(dataDir) is { } err) { MessageBox.Show($"Cannot write to the plan files folder:\n{dataDir}\n\n{err}"); return false; }
        _s.DataDir = dataDir;
        _s.Save();
        if (portChanged) MessageBox.Show("Restart DCSNavLink for the new port to take effect.");
        return true;
    }
}
