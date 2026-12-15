using System.Drawing;
using System.Reflection;

namespace NetTime.Gui;

public static class UiResources
{
    private static Stream? Open(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("NetTime.Gui." + name);

    public static Icon GetIcon(string fileName)
    {
        try
        {
            using var stream = Open(fileName);
            if (stream is not null)
                return new Icon(stream);
        }
        catch
        {
            // Fall back to the generic application icon.
        }
        return SystemIcons.Application;
    }

    public static Image? GetImage(string fileName)
    {
        try
        {
            using var stream = Open(fileName);
            if (stream is not null)
            {
                using var image = new Bitmap(stream);
                return new Bitmap(image);
            }
        }
        catch
        {
            // Image is optional.
        }
        return null;
    }

    public static Icon AppIcon => GetIcon("TCL.ICO");
    public static Icon GoodIcon => GetIcon("TCL-GOOD.ICO");
    public static Icon WarnIcon => GetIcon("TCL-WARN.ICO");
    public static Icon BadIcon => GetIcon("TCL-BAD.ICO");
    public static Image? Logo => GetImage("NetTimeLogo.jpg");
    public static Image? Clock => GetImage("clock.jpg");
}
