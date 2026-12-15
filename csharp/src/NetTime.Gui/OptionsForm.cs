using System.Drawing;
using NetTime.Core;

namespace NetTime.Gui;

public sealed class OptionsForm : Form
{
    private readonly ISyncHost? _host;
    private readonly string? _netTimeExePath;
    private readonly bool _applyIntegration;
    private readonly TextBox[] _hostBoxes = new TextBox[NetTimeConstants.MaxServers];
    private readonly ComboBox[] _protocols = new ComboBox[NetTimeConstants.MaxServers];
    private readonly NumericUpDown[] _ports = new NumericUpDown[NetTimeConstants.MaxServers];
    private readonly Button[] _findButtons = new Button[NetTimeConstants.MaxServers];
    private readonly NumericUpDown _syncFreq;
    private readonly NumericUpDown _lostSync;
    private readonly NumericUpDown _warnAdj;
    private readonly NumericUpDown _retry;
    private readonly CheckBox _neverWarn;
    private readonly CheckBox _serverMode;
    private readonly CheckBox _loadOnLogin;
    private readonly CheckBox _serviceOnBoot;
    private readonly Button _ok;
    private readonly Button _cancel;

    public OptionsForm(ServerConfig config, ISyncHost? host = null, string? netTimeExePath = null, bool applyIntegration = true)
    {
        _host = host;
        _netTimeExePath = netTimeExePath;
        _applyIntegration = applyIntegration;

        Text = "NetTime Options";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(640, 562);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var serverGroup = new GroupBox
        {
            Text = "Time Servers",
            Location = new Point(12, 12),
            Size = new Size(616, 232)
        };

        for (var i = 0; i < NetTimeConstants.MaxServers; i++)
        {
            var index = i;
            var top = 24 + i * 38;

            var numberLabel = new Label
            {
                Text = $"Server {i + 1}:",
                Location = new Point(12, top + 4),
                Size = new Size(66, 20)
            };
            _hostBoxes[i] = new TextBox
            {
                Location = new Point(80, top),
                Size = new Size(210, 24)
            };
            _protocols[i] = new ComboBox
            {
                Location = new Point(298, top),
                Size = new Size(140, 24),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _protocols[i].Items.AddRange(new object[] { "NTP", "RFC 868 (TCP)", "RFC 868 (UDP)" });
            _protocols[i].SelectedIndex = 0;
            _protocols[i].SelectedIndexChanged += (_, _) =>
            {
                var protocol = (TimeProtocol)Math.Clamp(_protocols[index].SelectedIndex, 0, 2);
                _ports[index].Value = ServerConfig.DefaultPortForProtocol(protocol);
            };

            var portLabel = new Label
            {
                Text = "Port:",
                Location = new Point(446, top + 4),
                Size = new Size(34, 20)
            };
            _ports[i] = new NumericUpDown
            {
                Location = new Point(482, top),
                Size = new Size(64, 24),
                Minimum = 1,
                Maximum = 65535,
                Value = NetTimeConstants.NtpPort,
                DecimalPlaces = 0
            };
            _findButtons[i] = new Button
            {
                Text = "Find...",
                Location = new Point(552, top - 2),
                Size = new Size(54, 28)
            };
            _findButtons[i].Click += async (_, _) => await FindServerAsync(index);

            serverGroup.Controls.AddRange(new Control[]
            {
                numberLabel, _hostBoxes[i], _protocols[i], portLabel, _ports[i], _findButtons[i]
            });
        }

        var autoConfig = new Button
        {
            Text = "Auto-configure...",
            Location = new Point(12, 252),
            Size = new Size(150, 30)
        };
        autoConfig.Click += async (_, _) => await AutoConfigAsync();

        var syncGroup = new GroupBox
        {
            Text = "Synchronization",
            Location = new Point(12, 290),
            Size = new Size(616, 152)
        };

        _syncFreq = MakeNumeric(230, 24, 1, 2_000_000_000, NetTimeConstants.DefaultSyncFreq);
        _retry = MakeNumeric(230, 54, 1, 2_000_000_000, NetTimeConstants.DefaultRetry);
        _lostSync = MakeNumeric(230, 84, 1, 2_000_000_000, NetTimeConstants.DefaultLostSync);
        _warnAdj = MakeNumeric(230, 114, 0, 2_000_000_000, NetTimeConstants.DefaultWarnAdj);

        syncGroup.Controls.AddRange(new Control[]
        {
            new Label { Text = "Sync every (seconds):", Location = new Point(12, 28), Size = new Size(210, 20) },
            _syncFreq,
            new Label { Text = "Retry when servers are down (s):", Location = new Point(12, 58), Size = new Size(210, 20) },
            _retry,
            new Label { Text = "Max free run (seconds):", Location = new Point(12, 88), Size = new Size(210, 20) },
            _lostSync,
            new Label { Text = "Warn if adjustment >= (s):", Location = new Point(12, 118), Size = new Size(210, 20) },
            _warnAdj
        });

        _neverWarn = new CheckBox
        {
            Text = "Never warn about large adjustments",
            Location = new Point(348, 22),
            Size = new Size(250, 22)
        };
        _neverWarn.CheckedChanged += (_, _) =>
        {
            if (_neverWarn.Checked)
            {
                _warnAdj.Value = 0;
                _warnAdj.Enabled = false;
            }
            else
            {
                if (_warnAdj.Value == 0)
                    _warnAdj.Value = NetTimeConstants.DefaultWarnAdj;
                _warnAdj.Enabled = true;
            }
        };

        _serverMode = new CheckBox
        {
            Text = "Act as a time server for other computers",
            Location = new Point(348, 56),
            Size = new Size(250, 22)
        };
        _loadOnLogin = new CheckBox
        {
            Text = "Show NetTime icon at logon",
            Location = new Point(348, 90),
            Size = new Size(250, 22)
        };
        _serviceOnBoot = new CheckBox
        {
            Text = "Start the NetTime service automatically at boot",
            Location = new Point(348, 124),
            Size = new Size(260, 22)
        };
        syncGroup.Controls.AddRange(new Control[] { _neverWarn, _serverMode, _loadOnLogin, _serviceOnBoot });

        _ok = new Button
        {
            Text = "OK",
            Location = new Point(420, 516),
            Size = new Size(95, 32)
        };
        _ok.Click += async (_, _) => await OnOkAsync();
        AcceptButton = _ok;

        _cancel = new Button
        {
            Text = "Cancel",
            Location = new Point(522, 516),
            Size = new Size(95, 32),
            DialogResult = DialogResult.Cancel
        };
        CancelButton = _cancel;

        Controls.AddRange(new Control[]
        {
            serverGroup, autoConfig, syncGroup, _ok, _cancel
        });

        ApplyConfigToControls(config);
    }

    public ServerConfig? ResultConfig { get; private set; }

    private static NumericUpDown MakeNumeric(int x, int y, decimal minimum, decimal maximum, decimal value) => new()
    {
        Location = new Point(x, y),
        Size = new Size(110, 24),
        Minimum = minimum,
        Maximum = maximum,
        Value = Math.Clamp(value, minimum, maximum),
        DecimalPlaces = 0,
        ThousandsSeparator = false
    };

    private void ApplyConfigToControls(ServerConfig config)
    {
        config = config.Sanitized();

        for (var i = 0; i < NetTimeConstants.MaxServers; i++)
        {
            if (i < config.Servers.Count)
            {
                var server = config.Servers[i];
                _hostBoxes[i].Text = server.Hostname;
                _protocols[i].SelectedIndex = Math.Clamp((int)server.Protocol, 0, 2);
                _ports[i].Value = Math.Clamp(server.Port, 1, 65535);
            }
            else
            {
                _hostBoxes[i].Text = "";
                _protocols[i].SelectedIndex = 0;
                _ports[i].Value = NetTimeConstants.NtpPort;
            }
        }

        _syncFreq.Value = Math.Clamp(config.SyncFreq, 1, 2_000_000_000);
        _retry.Value = Math.Clamp(config.Retry, 1, 2_000_000_000);
        _lostSync.Value = Math.Clamp(config.LostSync, 1, 2_000_000_000);
        _neverWarn.Checked = config.WarnAdj == 0;
        _warnAdj.Enabled = !_neverWarn.Checked;
        _warnAdj.Value = Math.Clamp(config.WarnAdj, 0, 2_000_000_000);
        _serverMode.Checked = config.Server;
        _loadOnLogin.Checked = config.LoadOnLogin;
        _serviceOnBoot.Checked = config.ServiceOnBoot;
    }

    private ServerConfig BuildConfig()
    {
        var config = new ServerConfig
        {
            SyncFreq = (int)_syncFreq.Value,
            LostSync = (int)_lostSync.Value,
            WarnAdj = _neverWarn.Checked ? 0 : (int)_warnAdj.Value,
            Retry = (int)_retry.Value,
            Server = _serverMode.Checked,
            LoadOnLogin = _loadOnLogin.Checked,
            ServiceOnBoot = _serviceOnBoot.Checked
        };

        for (var i = 0; i < NetTimeConstants.MaxServers; i++)
        {
            var hostname = _hostBoxes[i].Text.Trim();
            if (hostname.Length == 0)
                continue;

            config.Servers.Add(new ServerDef
            {
                Hostname = hostname,
                Protocol = (TimeProtocol)Math.Clamp(_protocols[i].SelectedIndex, 0, 2),
                Port = (int)_ports[i].Value
            });
        }

        return config;
    }

    private async Task FindServerAsync(int index)
    {
        using var form = new FindServerForm();
        if (form.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(form.SelectedServer))
        {
            _hostBoxes[index].Text = form.SelectedServer;
            _protocols[index].SelectedIndex = 0;
            _ports[index].Value = NetTimeConstants.NtpPort;
        }
        await Task.CompletedTask;
    }

    private async Task AutoConfigAsync()
    {
        using var form = new AutoConfigForm();
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            await Task.CompletedTask;
            return;
        }

        var selected = form.SelectedServers;
        for (var i = 0; i < NetTimeConstants.MaxServers; i++)
        {
            if (i < selected.Count)
            {
                _hostBoxes[i].Text = selected[i];
                _protocols[i].SelectedIndex = 0;
                _ports[i].Value = NetTimeConstants.NtpPort;
            }
            else
            {
                _hostBoxes[i].Text = "";
                _protocols[i].SelectedIndex = 0;
                _ports[i].Value = NetTimeConstants.NtpPort;
            }
        }
        await Task.CompletedTask;
    }

    private async Task OnOkAsync()
    {
        var config = BuildConfig();
        var problems = new List<string>();

        if (config.SyncFreq < 600 || config.Retry < 600)
        {
            problems.Add("* Update intervals lower than ten minutes are strongly discouraged when synchronizing to public servers, in order to avoid excessive bandwidth costs for the server operators.");
        }
        if (config.Retry < config.SyncFreq)
        {
            problems.Add("* The retry interval is the time to wait when a server is down. This should be higher than the normal sync interval, to avoid creating heavy traffic to a server that can't handle it.");
        }
        if (config.LostSync < config.SyncFreq + config.Retry * 2)
        {
            problems.Add("* The Max Free Run interval is the maximum amount of time that can elapse before we consider the local clock to be out of sync. It is recommended that this be long enough to allow at least two retries.");
        }

        if (problems.Count > 0)
        {
            var message = "The following problems were found with your configuration:\r\n\r\n" +
                          string.Join("\r\n\r\n", problems) +
                          "\r\n\r\nDo you want to correct these problems automatically?";
            if (MessageBox.Show(this, message, "NetTime", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                if (config.SyncFreq < 600)
                    config.SyncFreq = 600;
                if (config.Retry < 600)
                    config.Retry = 600;
                if (config.Retry < config.SyncFreq)
                    config.Retry = config.SyncFreq;
                var minLostSync = config.SyncFreq + config.Retry * 2;
                if (config.LostSync < minLostSync)
                    config.LostSync = minLostSync;

                ApplyConfigToControls(config);
                config = BuildConfig();
            }
        }

        if (_host is not null)
        {
            try
            {
                await _host.SetConfigAsync(config);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update NetTime: " + ex.Message, "NetTime",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        if (_applyIntegration && OperatingSystem.IsWindows())
        {
            if (!string.IsNullOrWhiteSpace(_netTimeExePath))
            {
                try
                {
                    WindowsIntegration.SetRunAtLogin(config.LoadOnLogin, _netTimeExePath);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not update the logon setting: " + ex.Message, "NetTime",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            try
            {
                if (WindowsIntegration.IsServiceInstalled())
                {
                    var current = WindowsIntegration.GetServiceAutoStart();
                    if (current is null || current.Value != config.ServiceOnBoot)
                        WindowsIntegration.SetServiceAutoStart(config.ServiceOnBoot);
                }
                else if (config.ServiceOnBoot)
                {
                    MessageBox.Show(this,
                        "The NetTime service is not installed. Run NetTime.ServiceConfig to install it.",
                        "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update the service startup setting: " + ex.Message, "NetTime",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        ResultConfig = config;
        DialogResult = DialogResult.OK;
        Close();
    }
}
