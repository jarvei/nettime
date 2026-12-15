using System.Drawing;
using NetTime.Core;

namespace NetTime.Gui;

public sealed class FindServerForm : Form
{
    private readonly TreeView _tree;
    private readonly ListBox _servers;
    private readonly ListBox _success;
    private readonly Button _test;
    private readonly Button _broadcast;
    private readonly Button _ok;
    private readonly Button _cancel;
    private readonly Dictionary<string, List<string>> _sections = new(StringComparer.OrdinalIgnoreCase);

    public FindServerForm()
    {
        Text = "Find Time Server";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(760, 520);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        _tree = new TreeView
        {
            Location = new Point(12, 12),
            Size = new Size(220, 420),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            HideSelection = false
        };
        _tree.AfterSelect += OnTreeAfterSelect;

        var serversLabel = new Label
        {
            Text = "Time servers in the selected country or region:",
            Location = new Point(244, 12),
            Size = new Size(480, 20)
        };
        _servers = new ListBox
        {
            Location = new Point(244, 34),
            Size = new Size(300, 300),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            IntegralHeight = false
        };

        _test = new Button
        {
            Text = "Test Server",
            Location = new Point(556, 34),
            Size = new Size(190, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _test.Click += OnTestClick;

        _broadcast = new Button
        {
            Text = "Broadcast for Servers",
            Location = new Point(556, 74),
            Size = new Size(190, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _broadcast.Click += OnBroadcastClick;

        var successLabel = new Label
        {
            Text = "Successful servers:",
            Location = new Point(244, 344),
            Size = new Size(300, 20),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        _success = new ListBox
        {
            Location = new Point(244, 366),
            Size = new Size(300, 100),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            IntegralHeight = false
        };

        _ok = new Button
        {
            Text = "OK",
            Location = new Point(556, 430),
            Size = new Size(190, 32),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        _ok.Click += OnOkClick;

        _cancel = new Button
        {
            Text = "Cancel",
            Location = new Point(556, 468),
            Size = new Size(190, 32),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.Cancel
        };
        CancelButton = _cancel;

        Controls.AddRange(new Control[]
        {
            _tree, serversLabel, _servers, _test, _broadcast, successLabel, _success, _ok, _cancel
        });

        LoadServerTree();
    }

    public string? SelectedServer { get; private set; }

    private void LoadServerTree()
    {
        var path = ServersIni.FindDefaultPath();
        if (path is null)
            return;

        var sections = ServersIni.Load(path);
        if (sections.Count == 0)
            return;

        var northAmerica = new TreeNode("North America");
        var unitedStates = new TreeNode("United States");
        northAmerica.Nodes.Add(unitedStates);
        _tree.Nodes.Add(northAmerica);

        var others = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase)
        {
            ["SA"] = new TreeNode("South America"),
            ["EU"] = new TreeNode("Europe"),
            ["AS"] = new TreeNode("Asia"),
            ["AF"] = new TreeNode("Africa"),
            ["OC"] = new TreeNode("Oceania"),
            ["OTHER"] = new TreeNode("Other")
        };

        foreach (var section in sections)
        {
            var dash = section.Name.IndexOf('-');
            var prefix = dash > 0 ? section.Name[..dash].ToUpperInvariant() : "OTHER";
            var country = dash > 0 && dash + 1 < section.Name.Length
                ? section.Name[(dash + 1)..]
                : section.Name;
            if (country.Length == 0)
                country = section.Name;

            switch (prefix)
            {
                case "NA":
                    northAmerica.Nodes.Add(new TreeNode(country) { Tag = section.Name });
                    break;
                case "US":
                    unitedStates.Nodes.Add(new TreeNode(country) { Tag = section.Name });
                    break;
                default:
                    if (!others.TryGetValue(prefix, out var parent))
                        parent = others["OTHER"];
                    parent.Nodes.Add(new TreeNode(country) { Tag = section.Name });
                    break;
            }

            _sections[section.Name] = section.Hosts;
        }

        // Add only the continent nodes that received children.
        foreach (var pair in others)
        {
            if (pair.Value.Nodes.Count > 0)
                _tree.Nodes.Add(pair.Value);
        }

        northAmerica.Expand();
    }

    private void OnTreeAfterSelect(object? sender, TreeViewEventArgs e)
    {
        if (e.Node?.Tag is not string section || !_sections.TryGetValue(section, out var hosts))
            return;

        _servers.BeginUpdate();
        try
        {
            _servers.Items.Clear();
            foreach (var host in hosts)
                _servers.Items.Add(host);
        }
        finally
        {
            _servers.EndUpdate();
        }
    }

    private async void OnTestClick(object? sender, EventArgs e)
    {
        if (_servers.SelectedItem is not string host)
        {
            MessageBox.Show(this, "Please select a server.", "NetTime",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetBusy(true);
        try
        {
            var result = await NtpClient.GetTimeAsync(host, NetTimeConstants.NtpPort);
            if (result.Status != ServerSyncStatus.Good)
            {
                MessageBox.Show(this, "Could not get the time from this host.", "NetTime",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var milliseconds = (int)Math.Round(result.NetLag.TotalMilliseconds);
            var local = result.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            MessageBox.Show(this,
                $"Host reports the time to be {local}. Net lag is {milliseconds} ms.",
                "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Information);

            _success.Items.Add($"{host} ({milliseconds} ms)");
            _success.SelectedIndex = _success.Items.Count - 1;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async void OnBroadcastClick(object? sender, EventArgs e)
    {
        SetBusy(true);
        try
        {
            var found = await NtpClient.FindServersViaBroadcastAsync();
            if (found.Count == 0)
            {
                MessageBox.Show(this, "No NTP servers responded to the broadcast.", "NetTime",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var existing = _servers.Items.Cast<object>()
                .Select(item => item.ToString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var host in found)
            {
                if (existing.Add(host))
                    _servers.Items.Add(host);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private void OnOkClick(object? sender, EventArgs e)
    {
        if (_success.SelectedItem is not string selected)
        {
            MessageBox.Show(this,
                "Please choose a server from the successes list prior to clicking OK, or click Cancel to exit without selecting a server.",
                "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var space = selected.IndexOf(' ');
        SelectedServer = space > 0 ? selected[..space] : selected;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void SetBusy(bool busy)
    {
        UseWaitCursor = busy;
        _test.Enabled = !busy;
        _broadcast.Enabled = !busy;
        _ok.Enabled = !busy;
        _tree.Enabled = !busy;
        _servers.Enabled = !busy;
    }
}
