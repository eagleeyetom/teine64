using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;

namespace Teine64Installer;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private readonly Button _installBtn;
    private readonly Button _uninstallBtn;
    private readonly Button _exitBtn;
    private readonly CheckBox _autostart;
    private readonly CheckBox _launchAfterInstall;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly string _installDir;
    private readonly string _exePathTarget;
    private byte[]? _payload;

    private const string ProductNameConst = "Teine64";

    public MainForm()
    {
        Text = "Teine64 Installer";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new System.Drawing.Size(420, 235);

        _installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductNameConst);
        _exePathTarget = Path.Combine(_installDir, "Teine64.exe");

    var lbl = new Label { AutoSize = true, Text = "Install Teine64 (NativeAOT) per-user into:", Left = 12, Top = 12 };
        var pathBox = new TextBox { Left = 12, Top = 32, Width = 390, ReadOnly = true, Text = _exePathTarget };

        _autostart = new CheckBox { Left = 12, Top = 60, Width = 300, Text = "Start with Windows" };
        _launchAfterInstall = new CheckBox { Left = 12, Top = 84, Width = 300, Text = "Start Teine64 after installation", Checked = true };

        _installBtn = new Button { Text = "Install", Left = 12, Width = 80, Top = 124 }; _installBtn.Click += (_, __) => Install();
        _uninstallBtn = new Button { Text = "Uninstall", Left = 100, Width = 80, Top = 124 }; _uninstallBtn.Click += (_, __) => Uninstall();
        _exitBtn = new Button { Text = "Exit", Left = 188, Width = 80, Top = 124 }; _exitBtn.Click += (_, __) => Close();

        _progress = new ProgressBar { Left = 12, Top = 164, Width = 390, Style = ProgressBarStyle.Blocks, Minimum = 0, Maximum = 100, Value = 0 };
        _status = new Label { Left = 12, Top = 194, Width = 390, AutoSize = false, Text = "Ready" };

        Controls.AddRange(new Control[] { lbl, pathBox, _autostart, _launchAfterInstall, _installBtn, _uninstallBtn, _exitBtn, _progress, _status });

        Load += (_, __) => DetectState();
    }

    private void DetectState()
    {
        _autostart.Checked = StartupRegistration.IsEnabled;
        if (File.Exists(_exePathTarget))
        {
            _status.Text = "Installed";
            _installBtn.Enabled = true;
            _uninstallBtn.Enabled = true;
        }
        else
        {
            _status.Text = "Not installed";
            _uninstallBtn.Enabled = false;
        }
    }

    private void Install()
    {
        try
        {
            _installBtn.Enabled = _uninstallBtn.Enabled = false;
            Directory.CreateDirectory(_installDir);
            _status.Text = "Extracting payload...";
            _progress.Value = 10;
            _payload ??= LoadPayload();
            if (_payload.Length == 0) throw new InvalidOperationException("Embedded payload empty.");
            StopRunningInstances();
            File.WriteAllBytes(_exePathTarget, _payload);
            _progress.Value = 70;

            StartMenuShortcut.CreateForInstalledApp(_exePathTarget);
            StartupRegistration.SetEnabled(_autostart.Checked, _exePathTarget);

            _progress.Value = 100;
            _status.Text = "Installed successfully.";

            if (_launchAfterInstall.Checked)
            {
                Process.Start(new ProcessStartInfo(_exePathTarget) { UseShellExecute = true });
                _status.Text = "Installed successfully. Teine64 is running in the system tray.";
            }
        }
        catch (Exception ex)
        {
            _status.Text = "Error: " + ex.Message;
        }
        finally
        {
            _installBtn.Enabled = true;
            _uninstallBtn.Enabled = File.Exists(_exePathTarget);
        }
    }

    private void Uninstall()
    {
        try
        {
            _installBtn.Enabled = _uninstallBtn.Enabled = false;
            _status.Text = "Uninstalling...";
            _progress.Value = 30;

            StopRunningInstances();

            if (File.Exists(_exePathTarget))
            {
                File.Delete(_exePathTarget);
            }

            if (Directory.Exists(_installDir) && Directory.GetFiles(_installDir).Length == 0)
            {
                Directory.Delete(_installDir);
            }

            StartupRegistration.SetEnabled(false, _exePathTarget);
            StartMenuShortcut.RemoveForInstalledApp();
            _progress.Value = 100;
            _status.Text = "Uninstalled.";
        }
        catch (Exception ex)
        {
            _status.Text = "Error: " + ex.Message;
        }
        finally
        {
            _installBtn.Enabled = true;
            _uninstallBtn.Enabled = File.Exists(_exePathTarget);
            _autostart.Checked = StartupRegistration.IsEnabled;
        }
    }

    private static void StopRunningInstances()
    {
        foreach (var p in Process.GetProcessesByName("Teine64"))
        {
            using (p)
            {
                try { p.CloseMainWindow(); if (!p.WaitForExit(500)) { p.Kill(); p.WaitForExit(5000); } } catch { }
            }
        }
    }

    private byte[] LoadPayload()
    {
        if (_payload is { Length: > 0 }) return _payload;
        // Embedded resource logical name: Teine64Payload
        var asm = Assembly.GetExecutingAssembly();
        var resName = "Teine64Payload"; // logical name from csproj
        // Some MSBuild will prefix with default namespace; attempt both
        string? fullName = null;
        foreach (var n in asm.GetManifestResourceNames())
            if (n.EndsWith(resName, StringComparison.OrdinalIgnoreCase)) { fullName = n; break; }
        if (fullName == null) throw new InvalidOperationException("Embedded payload resource not found.");
        using var s = asm.GetManifestResourceStream(fullName)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

}
