using System.Drawing;

namespace NetTime.Gui;

public sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About NetTime";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(470, 340);
        Font = new Font("Segoe UI", 9F);
        Icon = UiResources.AppIcon;

        var picture = new PictureBox
        {
            Location = new Point(16, 18),
            Size = new Size(145, 145),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = UiResources.Logo ?? UiResources.Clock
        };

        var title = new Label
        {
            Text = "Network Time",
            Location = new Point(178, 20),
            Size = new Size(276, 32),
            Font = new Font("Segoe UI", 16F, FontStyle.Bold)
        };
        var version = new Label
        {
            Text = "NetTime 3.0.0 (C#/.NET port)",
            Location = new Point(180, 56),
            Size = new Size(270, 20)
        };
        var description = new Label
        {
            Text = "Keeps this PC's clock synchronized with NTP and RFC 868 time servers. Runs as a Windows 10/11 service and provides a notification-area user interface.",
            Location = new Point(180, 84),
            Size = new Size(272, 78)
        };
        var attribution = new Label
        {
            Text = "Based on NetTime 2.0 by Graham Mainwaring. The original NetTime license permits use, modification and redistribution provided this attribution is not removed.",
            Location = new Point(18, 182),
            Size = new Size(434, 78)
        };
        var license = new Label
        {
            Text = "Runs as a Windows service; no legacy Windows 95/98/ME or Delphi components are used.",
            Location = new Point(18, 262),
            Size = new Size(434, 22)
        };
        var ok = new Button
        {
            Text = "OK",
            Location = new Point(356, 296),
            Size = new Size(95, 30),
            DialogResult = DialogResult.OK
        };
        AcceptButton = ok;

        Controls.AddRange(new Control[]
        {
            picture, title, version, description, attribution, license, ok
        });
    }

}
