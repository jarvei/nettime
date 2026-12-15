namespace NetTime.ServiceConfig;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        var uninstall = args.Any(a =>
            a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
        var installDir = args.FirstOrDefault(a => !a.StartsWith('-') && !a.StartsWith('/') && Directory.Exists(a));
        installDir ??= AppContext.BaseDirectory;

        if (uninstall)
        {
            var result = ServiceInstaller.Uninstall(installDir);
            MessageBox.Show(result.Message, "NetTime Service Installer", MessageBoxButtons.OK,
                result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            return result.Success ? 0 : 1;
        }

        Application.Run(new ServiceWizardForm(installDir));
        return 0;
    }
}
