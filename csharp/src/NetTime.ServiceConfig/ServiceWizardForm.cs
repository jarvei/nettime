using System.Drawing;
using NetTime.Core;
using NetTime.Gui;

namespace NetTime.ServiceConfig;

public sealed class ServiceWizardForm : Form
{
    private readonly string _installDir;
    private readonly Button _uninstall;

    public ServiceWizardForm(string installDir)
    {
        _installDir = installDir;

        Text = "NetTime Service Installer";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 245);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var title = new Label
        {
            Text = "Install the NetTime service",
            Location = new Point(20, 18),
            Size = new Size(470, 28),
            Font = new Font("Segoe UI", 12F, FontStyle.Bold)
        };
        var explanation = new Label
        {
            Text = "The NetTime service keeps this PC's clock synchronized with NTP and RFC 868 time servers in the background, even when no user is logged on. You will be asked to configure time servers and synchronization settings on the next screen.",
            Location = new Point(20, 54),
            Size = new Size(480, 64)
        };
        var installed = OperatingSystem.IsWindows() && WindowsIntegration.IsServiceInstalled();
        var status = new Label
        {
            Text = installed ? "The NetTime service is currently installed." : "The NetTime service is not installed.",
            Location = new Point(20, 126),
            Size = new Size(480, 20)
        };

        var install = new Button
        {
            Text = "Install NetTime Service",
            Location = new Point(20, 170),
            Size = new Size(190, 36)
        };
        install.Click += async (_, _) => await OnInstallClickAsync();

        _uninstall = new Button
        {
            Text = "Uninstall",
            Location = new Point(220, 170),
            Size = new Size(120, 36),
            Visible = installed
        };
        _uninstall.Click += (_, _) => OnUninstallClick();

        var exit = new Button
        {
            Text = "Exit",
            Location = new Point(400, 170),
            Size = new Size(100, 36),
            DialogResult = DialogResult.Cancel
        };
        CancelButton = exit;

        Controls.AddRange(new Control[] { title, explanation, status, install, _uninstall, exit });
    }

    private async Task OnInstallClickAsync()
    {
        var current = new ConfigStore().Load();
        // Like the original SvcConfigEssential dialog, default both startup options
        // to enabled during installation; the user can still uncheck them.
        current.ServiceOnBoot = true;
        current.LoadOnLogin = true;
        var trayExe = Path.Combine(_installDir, "NetTime.exe");
        using var options = new OptionsForm(current, host: null, netTimeExePath: trayExe, applyIntegration: false);
        if (options.ShowDialog(this) != DialogResult.OK || options.ResultConfig is null)
            return;

        var result = ServiceInstaller.Install(_installDir, options.ResultConfig);
        MessageBox.Show(this, result.Message, "NetTime Service Installer", MessageBoxButtons.OK,
            result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        if (result.Success)
            Close();
        await Task.CompletedTask;
    }

    private void OnUninstallClick()
    {
        if (MessageBox.Show(this,
                "Stop and remove the NetTime service and its logon entry?",
                "NetTime Service Installer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        var result = ServiceInstaller.Uninstall(_installDir);
        MessageBox.Show(this, result.Message, "NetTime Service Installer", MessageBoxButtons.OK,
            result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        if (result.Success)
            Close();
    }
}
