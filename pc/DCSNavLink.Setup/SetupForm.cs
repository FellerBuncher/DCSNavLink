using DCSNavLink.Core.Install;

namespace DCSNavLink.Setup;

/// <summary>Single-page wizard. Built in code, no designer files.</summary>
public sealed class SetupForm : Form
{
    readonly InstallOptions _o;
    readonly TextBox _dir = new() { Width = 380 };
    readonly CheckedListBox _profiles = new() { Width = 470, Height = 90, CheckOnClick = true };
    readonly CheckBox _runtime = new() { AutoSize = true, Checked = true };
    readonly CheckBox _start = new() { Text = "Start Menu shortcut", AutoSize = true, Checked = true };
    readonly CheckBox _desktop = new() { Text = "Desktop shortcut", AutoSize = true };
    readonly CheckBox _auto = new() { Text = "Start with Windows (runs quietly in the tray)", AutoSize = true, Checked = true };
    readonly CheckBox _launch = new() { Text = "Start DCSNavLink when done", AutoSize = true, Checked = true };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 470, Height = 120 };
    readonly Button _install = new() { Text = "Install", AutoSize = true };
    readonly Button _close = new() { Text = "Cancel", AutoSize = true };

    public SetupForm(InstallOptions o)
    {
        _o = o;
        Text = $"DCSNavLink {Installer.Version} Setup";
        var asm = typeof(SetupForm).Assembly;
        Icon = new Icon(asm.GetManifestResourceStream("app.ico")!);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);

        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        Label L(string t, bool bold = false) => new()
        {
            Text = t, AutoSize = true, MaximumSize = new Size(480, 0), Margin = new Padding(0, bold ? 10 : 2, 0, 2),
            Font = bold ? new Font(Font, FontStyle.Bold) : Font,
        };

        // header: badge + title
        var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        header.Controls.Add(new PictureBox
        {
            Image = Image.FromStream(asm.GetManifestResourceStream("badge-128.png")!),
            SizeMode = PictureBoxSizeMode.Zoom, Width = 96, Height = 96, Margin = new Padding(0, 0, 12, 0),
        });
        header.Controls.Add(new Label
        {
            Text = "DCSNavLink", AutoSize = true, Font = new Font(Font.FontFamily, 18, FontStyle.Bold),
            Margin = new Padding(0, 32, 0, 0),
        });
        col.Controls.Add(header);
        col.Controls.Add(L("Installs the DCSNavLink PC companion for your own Windows account (no admin rights needed)."));

        col.Controls.Add(L("Install folder", true));
        var dirRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        _dir.Text = o.InstallDir;
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = _dir.Text, UseDescriptionForTitle = true, Description = "Install folder" };
            if (d.ShowDialog(this) == DialogResult.OK) _dir.Text = Path.Combine(d.SelectedPath, "DCSNavLink");
        };
        dirRow.Controls.AddRange(new Control[] { _dir, browse });
        col.Controls.Add(dirRow);

        bool hasRuntime = WindowsIntegration.DesktopRuntimeInstalled(Installer.RuntimeMajor);
        col.Controls.Add(L(".NET runtime", true));
        if (hasRuntime) col.Controls.Add(L($"✓ .NET {Installer.RuntimeMajor} Desktop Runtime is installed."));
        else
        {
            _runtime.Text = $"Download and install the .NET {Installer.RuntimeMajor} Desktop Runtime from Microsoft (required, ~60 MB)";
            col.Controls.Add(_runtime);
        }

        col.Controls.Add(L("DCS hook", true));
        col.Controls.Add(L("Export.lua is EDITED, not replaced: one line is appended at the end and all existing lines " +
                           "(SRS, Tacview, DCS-BIOS, …) stay as they are. A copy is saved as Export.lua.dcsnavlink.bak. " +
                           "Uninstalling removes only that line."));
        foreach (var p in o.DcsProfiles) _profiles.Items.Add(p, true);
        col.Controls.Add(_profiles);
        var add = new Button { Text = "Add another Saved Games\\DCS folder…", AutoSize = true };
        add.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Your Saved Games\\DCS (or DCS.openbeta) folder" };
            if (d.ShowDialog(this) == DialogResult.OK && !_profiles.Items.Contains(d.SelectedPath)) _profiles.Items.Add(d.SelectedPath, true);
        };
        col.Controls.Add(add);
        if (o.DcsProfiles.Count == 0) col.Controls.Add(L("No DCS profile found yet. Start DCS once, add the folder above, or install the hook later from the tray menu."));

        col.Controls.Add(L("Options", true));
        col.Controls.AddRange(new Control[] { _start, _desktop, _auto, _launch });
        col.Controls.Add(_log);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Width = 470 };
        buttons.Controls.AddRange(new Control[] { _close, _install });
        col.Controls.Add(buttons);
        Controls.Add(col);
        AcceptButton = _install;

        _close.Click += (_, _) => Close();
        _install.Click += async (_, _) => await DoInstall();
    }

    async Task DoInstall()
    {
        _o.InstallDir = _dir.Text.Trim();
        _o.DcsProfiles = _profiles.CheckedItems.Cast<string>().ToList();
        _o.InstallRuntimeIfMissing = _runtime.Checked;
        _o.StartMenuShortcut = _start.Checked;
        _o.DesktopShortcut = _desktop.Checked;
        _o.Autostart = _auto.Checked;
        _o.LaunchAfter = _launch.Checked;

        _install.Enabled = false;
        _close.Enabled = false;
        void Log(string s) => BeginInvoke(() => _log.AppendText(s + Environment.NewLine));
        try
        {
            await Task.Run(() => Installer.Run(_o, Log));
            Log("Done.");
            _close.Text = "Finish";
        }
        catch (Exception ex)
        {
            Log("FAILED: " + ex.Message);
            _install.Enabled = true;
        }
        finally { _close.Enabled = true; }
    }
}
