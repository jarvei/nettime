using System.Drawing;
using NetTime.Core;

namespace NetTime.Gui;

public sealed class AutoConfigForm : Form
{
    private readonly Label _lblTotal;
    private readonly Label _lblChecked;
    private readonly Label _lblGood;
    private readonly Label _lblBad;
    private readonly ProgressBar _progress;
    private readonly Label[] _serverLabels = new Label[NetTimeConstants.MaxServers];
    private readonly Button _more;
    private readonly Button _ok;
    private readonly Button _cancel;
    private readonly CancellationTokenSource _cts = new();

    private List<ServerTimeData> _pool = new();
    private int _nextLabel;
    private bool _completed;

    public AutoConfigForm()
    {
        Text = "Auto-Configure Time Server";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(560, 360);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var intro = new Label
        {
            Text = "NetTime is looking for time servers. This may take a while. It checks the servers listed in Servers.ini and any servers that answer an NTP broadcast.",
            Location = new Point(16, 14),
            Size = new Size(524, 42)
        };

        var totalCaption = new Label { Text = "Servers in list:", Location = new Point(16, 68), Size = new Size(110, 20) };
        _lblTotal = new Label { Text = "0", Location = new Point(130, 68), Size = new Size(60, 20) };
        var checkedCaption = new Label { Text = "Checked:", Location = new Point(16, 92), Size = new Size(110, 20) };
        _lblChecked = new Label { Text = "0", Location = new Point(130, 92), Size = new Size(60, 20) };
        var goodCaption = new Label { Text = "Good:", Location = new Point(16, 116), Size = new Size(110, 20) };
        _lblGood = new Label { Text = "0", Location = new Point(130, 116), Size = new Size(60, 20) };
        var badCaption = new Label { Text = "Bad:", Location = new Point(16, 140), Size = new Size(110, 20) };
        _lblBad = new Label { Text = "0", Location = new Point(130, 140), Size = new Size(60, 20) };

        _progress = new ProgressBar
        {
            Location = new Point(200, 68),
            Size = new Size(340, 24),
            Minimum = 0,
            Maximum = 1
        };

        for (var i = 0; i < _serverLabels.Length; i++)
        {
            _serverLabels[i] = new Label
            {
                Text = "",
                Location = new Point(16, 180 + i * 22),
                Size = new Size(524, 20)
            };
        }

        _more = new Button
        {
            Text = "More Servers",
            Location = new Point(16, 310),
            Size = new Size(130, 32),
            Visible = false
        };
        _more.Click += (_, _) =>
        {
            if (_completed)
                SelectNextBatch();
        };

        _ok = new Button
        {
            Text = "OK",
            Location = new Point(338, 310),
            Size = new Size(95, 32),
            Enabled = false
        };
        _ok.Click += (_, _) =>
        {
            if (!_completed)
                return;
            DialogResult = DialogResult.OK;
            Close();
        };

        _cancel = new Button
        {
            Text = "Cancel",
            Location = new Point(443, 310),
            Size = new Size(95, 32),
            DialogResult = DialogResult.Cancel
        };
        CancelButton = _cancel;

        Controls.AddRange(new Control[]
        {
            intro, totalCaption, _lblTotal, checkedCaption, _lblChecked,
            goodCaption, _lblGood, badCaption, _lblBad, _progress,
            _more, _ok, _cancel
        });
        Controls.AddRange(_serverLabels);

        Shown += async (_, _) => await RunAsync();
    }

    public IReadOnlyList<string> SelectedServers
    {
        get
        {
            var result = new List<string>();
            foreach (var label in _serverLabels)
            {
                var text = label.Text.Trim();
                if (text.Length == 0)
                    continue;
                var comma = text.IndexOf(',');
                result.Add((comma > 0 ? text[..comma] : text).Trim());
            }
            return result;
        }
    }

    private async Task RunAsync()
    {
        try
        {
            var iniPath = ServersIni.FindDefaultPath();
            var progress = new Progress<ProbeProgress>(OnProgress);
            var all = await AutoConfig.FindAllAsync(
                iniPath,
                includeBroadcast: true,
                maxConcurrency: 64,
                progress,
                _cts.Token);

            if (IsDisposed || _cts.IsCancellationRequested)
                return;

            var good = all.Where(d => d.Status == ServerSyncStatus.Good).ToList();
            if (good.Count == 0)
            {
                MessageBox.Show(this,
                    "Could not connect to any servers. Either you are not connected to the Internet, or you are behind a firewall that does not allow NTP traffic. Contact your network administrator or ISP.",
                    "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            ServerSelector.NormalizeTimes(good);
            _pool = good;
            _completed = true;
            _ok.Enabled = true;
            SelectNextBatch();
        }
        catch (OperationCanceledException)
        {
            // User cancelled.
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested && !IsDisposed)
            {
                MessageBox.Show(this, ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }
    }

    private void OnProgress(ProbeProgress progress)
    {
        if (IsDisposed)
            return;

        _lblTotal.Text = progress.Total.ToString();
        _lblChecked.Text = progress.Checked.ToString();
        _lblGood.Text = progress.Good.ToString();
        _lblBad.Text = progress.Bad.ToString();
        _progress.Maximum = Math.Max(1, progress.Total);
        _progress.Value = Math.Min(progress.Checked, _progress.Maximum);
    }

    private void SelectNextBatch()
    {
        if (_nextLabel >= NetTimeConstants.MaxServers || _pool.Count == 0)
        {
            _more.Visible = false;
            return;
        }

        var batch = ServerSelector.SelectServers(_pool, NetTimeConstants.MaxServers - _nextLabel);
        foreach (var server in batch)
        {
            if (_nextLabel >= NetTimeConstants.MaxServers)
                break;
            _serverLabels[_nextLabel].Text =
                $"{server.Host}, netlag = {(int)Math.Round(server.NetLag.TotalMilliseconds)} ms.";
            _nextLabel++;
        }

        _more.Visible = _nextLabel < NetTimeConstants.MaxServers && _pool.Count > 0 && batch.Count > 0;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cts.Cancel();
        base.OnFormClosing(e);
    }
}
