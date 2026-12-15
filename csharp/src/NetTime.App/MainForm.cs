using System.Drawing;
using NetTime.Core;
using NetTime.Gui;

namespace NetTime.App;

public sealed class MainForm : Form
{
    private readonly ISyncHost _host;
    private readonly bool _startMinimized;
    private readonly Label _lblTime;
    private readonly Label _lblGoodness;
    private readonly Label _lblLastSync;
    private readonly Label _lblSource;
    private readonly Label[] _serverLabels = new Label[NetTimeConstants.MaxServers];
    private readonly PictureBox _statusPicture;
    private readonly Button _btnSettings;
    private readonly Button _btnUpdateNow;
    private readonly Button _btnStop;
    private readonly Button _btnHide;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _trayMenu;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Icon _goodIcon;
    private readonly Icon _warnIcon;
    private readonly Icon _badIcon;

    private ServerStatusBlock? _lastStatus;
    private Icon? _currentIcon;
    private bool _exiting;
    private bool _polling;
    private bool _startupOptionsChecked;

    public MainForm(ISyncHost host, bool startMinimized)
    {
        _host = host;
        _startMinimized = startMinimized;

        _goodIcon = UiResources.GoodIcon;
        _warnIcon = UiResources.WarnIcon;
        _badIcon = UiResources.BadIcon;

        Text = "Network Time";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(480, 312);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var timeLabel = new Label { Text = "Time:", Location = new Point(16, 18), Size = new Size(42, 22) };
        _lblTime = new Label
        {
            Text = "Unknown",
            Location = new Point(60, 10),
            Size = new Size(400, 34),
            Font = new Font("Segoe UI", 18F, FontStyle.Bold)
        };

        _statusPicture = new PictureBox
        {
            Location = new Point(16, 52),
            Size = new Size(32, 32),
            SizeMode = PictureBoxSizeMode.CenterImage
        };

        _lblGoodness = new Label
        {
            Text = "Waiting for clock signal",
            Location = new Point(60, 54),
            Size = new Size(400, 24),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold)
        };

        var lastSyncLabel = new Label { Text = "Last Sync:", Location = new Point(16, 92), Size = new Size(72, 20) };
        _lblLastSync = new Label { Text = "No synchronization yet", Location = new Point(92, 92), Size = new Size(370, 20) };

        _lblSource = new Label
        {
            Text = "Server Type: Windows Service (NetTimeSvc)",
            Location = new Point(16, 116),
            Size = new Size(444, 20)
        };

        var serversTitle = new Label
        {
            Text = "Individual Time Servers:",
            Location = new Point(16, 146),
            Size = new Size(220, 20)
        };

        for (var i = 0; i < _serverLabels.Length; i++)
        {
            _serverLabels[i] = new Label
            {
                Text = "",
                Location = new Point(16, 170 + i * 20),
                Size = new Size(444, 18)
            };
        }

        _btnSettings = new Button { Text = "Settings...", Location = new Point(16, 268), Size = new Size(104, 30) };
        _btnSettings.Click += async (_, _) => await ShowOptionsAsync();

        _btnUpdateNow = new Button { Text = "Update Now", Location = new Point(128, 268), Size = new Size(104, 30) };
        _btnUpdateNow.Click += async (_, _) => await DoUpdateNowAsync(showSuccess: false);

        _btnStop = new Button
        {
            Text = "Stop",
            Location = new Point(240, 268),
            Size = new Size(72, 30),
            Visible = _host.IsService
        };
        _btnStop.Click += OnStopClick;

        _btnHide = new Button { Text = "Hide", Location = new Point(372, 268), Size = new Size(92, 30) };
        _btnHide.Click += (_, _) => Hide();

        Controls.AddRange(new Control[]
        {
            timeLabel, _lblTime, _statusPicture, _lblGoodness, lastSyncLabel, _lblLastSync,
            _lblSource, serversTitle, _btnSettings, _btnUpdateNow, _btnStop, _btnHide
        });
        Controls.AddRange(_serverLabels);

        _trayMenu = new ContextMenuStrip();
        var propertiesItem = new ToolStripMenuItem("&Properties", null, (_, _) => ShowMain());
        propertiesItem.Font = new Font(propertiesItem.Font, FontStyle.Bold);
        var updateItem = new ToolStripMenuItem("&Update Now", null, async (_, _) => await DoUpdateNowAsync(showSuccess: true));
        var aboutItem = new ToolStripMenuItem("&About", null, (_, _) =>
        {
            using var form = new AboutForm();
            ShowDialogOnTop(form);
        });
        var exitItem = new ToolStripMenuItem("E&xit", null, (_, _) => ExitApplication());
        _trayMenu.Items.Add(propertiesItem);
        _trayMenu.Items.Add(updateItem);
        _trayMenu.Items.Add(aboutItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _tray = new NotifyIcon
        {
            Icon = _badIcon,
            Text = "Network Time Synchronization",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowMain();

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += async (_, _) =>
        {
            UpdateClock();
            await PollAsync();
        };

        _host.ExitRequested += OnHostExitRequested;
        _host.LargeAdjustHandler = HandleLargeAdjustAsync;

        UpdateClock();
        ApplyUnavailable("Service not running");
    }

    private void OnHostExitRequested()
    {
        RunOnUi(ExitApplication);
    }

    private Task<bool> HandleLargeAdjustAsync(DateTimeOffset serverTime, DateTimeOffset stationTime)
    {
        return InvokeOnUiAsync(() =>
        {
            var serverText = serverTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var stationText = stationTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            using var form = new WarningForm(serverText, stationText);
            ShowDialogOnTop(form);
            return form.AcceptUpdate;
        });
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);

        try
        {
            if (_startMinimized)
            {
                ShowInTaskbar = false;
                Hide();
            }

            _timer.Start();
            await PollAsync();

            if (!_startupOptionsChecked)
            {
                _startupOptionsChecked = true;
                if (_lastStatus is { } status && status.Config.Servers.Count == 0)
                    await ShowOptionsAsync();
            }
        }
        catch (Exception ex)
        {
            // An async void handler must never let an exception escape: it would kill the app.
            if (!_exiting)
                ShowMessage(ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateClock()
    {
        _lblTime.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    }

    private async Task PollAsync()
    {
        if (_polling || _exiting)
            return;

        _polling = true;
        try
        {
            var status = await _host.GetStatusAsync();
            if (_exiting)
                return;
            _lastStatus = status;
            ApplyStatus(status);
        }
        catch (Exception ex)
        {
            if (!_exiting)
                ApplyUnavailable(ex.Message);
        }
        finally
        {
            _polling = false;
        }
    }

    private void ApplyStatus(ServerStatusBlock status)
    {
        var tip = "Network Time Synchronization";

        if (status.LastUpdateTimeUtc is { } lastUpdate && lastUpdate != default)
        {
            var local = lastUpdate.ToLocalTime();
            _lblLastSync.Text = local.ToString("yyyy-MM-dd HH:mm:ss");
            tip += "\nLast Sync: " + local.ToString("yyyy-MM-dd HH:mm:ss");
        }
        else
        {
            _lblLastSync.Text = "No synchronization yet";
        }

        Icon icon;
        if (status.Active && status.Status.Synchronized)
        {
            _lblGoodness.Text = "Time is synchronized.";
            var allGood = true;
            for (var i = 0; i < status.Config.Servers.Count && i < NetTimeConstants.MaxServers; i++)
            {
                var serverStatus = GetStatusAt(status, i);
                if (serverStatus is ServerSyncStatus.Good or ServerSyncStatus.Unconfigured)
                    continue;
                allGood = false;
                break;
            }
            icon = allGood ? _goodIcon : _warnIcon;
        }
        else
        {
            if (!status.Active)
                _lblGoodness.Text = "Service is not active";
            else if (!string.IsNullOrWhiteSpace(status.LastError))
                _lblGoodness.Text = "CLOCK UPDATE FAILED";
            else
                _lblGoodness.Text = "CLOCK SYNC LOST!";

            tip += "\n" + (string.IsNullOrWhiteSpace(status.LastError) ? _lblGoodness.Text : status.LastError);
            icon = _badIcon;
        }

        for (var i = 0; i < NetTimeConstants.MaxServers; i++)
        {
            if (i >= status.Config.Servers.Count || i >= status.Config.ServerCount)
            {
                _serverLabels[i].Text = "";
                continue;
            }

            var host = status.Config.Servers[i].Hostname;
            var serverStatus = GetStatusAt(status, i);
            var text = serverStatus switch
            {
                ServerSyncStatus.Good => "Good",
                ServerSyncStatus.Failed => "Failed",
                ServerSyncStatus.Wrong => "Wrong",
                _ => ""
            };
            _serverLabels[i].Text = text.Length == 0 ? "" : $"{host}: {text}";
        }

        _lblSource.Text = _host.IsService
            ? "Server Type: Windows Service (NetTimeSvc)"
            : "Server Type: In-Process Thread";

        SetIcon(icon);
        _tray.Text = Truncate(tip, 63);
    }

    private static ServerSyncStatus GetStatusAt(ServerStatusBlock status, int index)
    {
        if (status.Status.ServerStatus is null || index < 0 || index >= status.Status.ServerStatus.Length)
            return ServerSyncStatus.Unconfigured;
        return status.Status.ServerStatus[index];
    }

    private void ApplyUnavailable(string reason)
    {
        _lblGoodness.Text = "Service not running";
        _lblLastSync.Text = "No synchronization yet";
        _lblSource.Text = "Server Type: Windows Service (not reachable)";
        foreach (var label in _serverLabels)
            label.Text = "";
        SetIcon(_badIcon);
        _tray.Text = "Network Time Synchronization\nService unavailable";
    }

    private void SetIcon(Icon icon)
    {
        if (ReferenceEquals(_currentIcon, icon))
            return;

        _currentIcon = icon;
        var old = _statusPicture.Image;
        _statusPicture.Image = icon.ToBitmap();
        old?.Dispose();
        _tray.Icon = icon;
        Icon = icon;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private async Task ShowOptionsAsync()
    {
        var config = _lastStatus?.Config ?? new ConfigStore().Load();
        using var form = new OptionsForm(config, _host, Environment.ProcessPath);
        var result = ShowDialogOnTop(form);
        if (result == DialogResult.OK)
            await PollAsync();
    }

    private async Task DoUpdateNowAsync(bool showSuccess)
    {
        if (_exiting)
            return;

        var previousCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            var ok = await _host.UpdateNowAsync();
            if (!ok)
            {
                ShowMessage("Error: Could not update.", "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            else if (showSuccess)
            {
                ShowMessage("Update successful. The time is now " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ".",
                    "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            await PollAsync();
        }
        catch (Exception ex)
        {
            ShowMessage("Error: Could not update. " + ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = previousCursor;
        }
    }

    private async void OnStopClick(object? sender, EventArgs e)
    {
        if (ShowMessage(
                "This shut down the currently running service and exit NetTime. Are you sure you want to do this?",
                "NetTime", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
            return;

        try
        {
            await _host.KillEverythingAsync();
        }
        catch (Exception ex)
        {
            ShowMessage(ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        ExitApplication();
    }

    private void ShowMain()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        if (_exiting)
            return;

        _exiting = true;
        _timer.Stop();
        _tray.Visible = false;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _trayMenu.Dispose();
        _host.ExitRequested -= OnHostExitRequested;
        try
        {
            _host.DisposeAsync().AsTask().Wait(1500);
        }
        catch
        {
            // The process is exiting.
        }

        base.OnFormClosed(e);
    }

    private DialogResult ShowDialogOnTop(Form dialog)
    {
        if (Visible && IsHandleCreated)
            return dialog.ShowDialog(this);
        dialog.StartPosition = FormStartPosition.CenterScreen;
        return dialog.ShowDialog();
    }

    private DialogResult ShowMessage(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        if (Visible && IsHandleCreated)
            return MessageBox.Show(this, text, caption, buttons, icon);
        return MessageBox.Show(text, caption, buttons, icon);
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed)
            return;
        if (InvokeRequired && IsHandleCreated)
        {
            try
            {
                BeginInvoke(action);
            }
            catch
            {
                // The form is shutting down.
            }
        }
        else
        {
            action();
        }
    }

    private Task<T> InvokeOnUiAsync<T>(Func<T> function)
    {
        if (IsDisposed)
            return Task.FromResult(default(T)!);

        if (!InvokeRequired)
            return Task.FromResult(function());

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BeginInvoke(new Action(() =>
            {
                try
                {
                    completion.TrySetResult(function());
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }));
        }
        catch
        {
            completion.TrySetResult(default!);
        }

        return completion.Task;
    }
}
