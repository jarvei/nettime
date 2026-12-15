using System.Drawing;

namespace NetTime.Gui;

public sealed class WarningForm : Form
{
    private readonly RadioButton _update;
    private readonly RadioButton _shutdown;

    public WarningForm(string serverTime, string stationTime)
    {
        Text = "Large Adjustment Warning";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(480, 250);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var explanation = new Label
        {
            Text = "The NetTime program has found a large difference between the time reported on the server and the time currently set on the workstation.",
            Location = new Point(16, 14),
            Size = new Size(446, 42)
        };

        var serverLabel = new Label { Text = "Server Time:", Location = new Point(24, 66), Size = new Size(110, 20) };
        var serverValue = new Label { Text = serverTime, Location = new Point(140, 66), Size = new Size(320, 20) };
        var stationLabel = new Label { Text = "Station Time:", Location = new Point(24, 92), Size = new Size(110, 20) };
        var stationValue = new Label { Text = stationTime, Location = new Point(140, 92), Size = new Size(320, 20) };

        var question = new Label { Text = "Do you want to:", Location = new Point(24, 126), Size = new Size(200, 20) };
        _update = new RadioButton
        {
            Text = "Update the workstation time",
            Location = new Point(36, 148),
            Size = new Size(400, 22),
            Checked = true
        };
        _shutdown = new RadioButton
        {
            Text = "Shut down the NetTime service",
            Location = new Point(36, 172),
            Size = new Size(400, 22)
        };

        var ok = new Button
        {
            Text = "OK",
            Location = new Point(366, 206),
            Size = new Size(95, 30),
            DialogResult = DialogResult.OK
        };
        AcceptButton = ok;

        Controls.AddRange(new Control[]
        {
            explanation, serverLabel, serverValue, stationLabel, stationValue,
            question, _update, _shutdown, ok
        });
    }

    public bool AcceptUpdate => _update.Checked;
}
