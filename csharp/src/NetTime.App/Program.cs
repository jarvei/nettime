using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using NetTime.Core;
using NetTime.Gui;

namespace NetTime.App;

internal static class Program
{
    private static readonly object LogGate = new();

    /// <summary>
    /// Traza operativa en %ProgramData%\NetTime\nettime.log. Sin esto un fallo al
    /// escribir el reloj solo aparece en un tooltip y no queda rastro de por que
    /// no se actualizo la hora.
    /// </summary>
    internal static void Log(string message)
    {
        Debug.WriteLine(message);
        try
        {
            var directory = ConfigStore.DefaultDirectory;
            Directory.CreateDirectory(directory);
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [ui] {message}{Environment.NewLine}";
            lock (LogGate)
            {
                File.AppendAllText(Path.Combine(directory, "nettime.log"), line, Encoding.UTF8);
            }
        }
        catch
        {
            // Un log que falla no puede tumbar la aplicacion.
        }
    }

    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        Log($"NetTime arrancado. Elevado={IsElevated()} PID={Environment.ProcessId}");

        var minimized = args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/MINIMIZED", StringComparison.OrdinalIgnoreCase));

        using var uiMutex = new Mutex(initiallyOwned: true, name: NetTimeConstants.UiMutexName, out var createdNew);
        if (!createdNew)
        {
            Log("Ya hay una instancia de la interfaz en marcha; esta sale sin hacer nada.");
            return;
        }

        ISyncHost? host = null;
        var pipeHost = new PipeSyncHost();
        try
        {
            if (pipeHost.TryConnectAsync(TimeSpan.FromMilliseconds(700)).GetAwaiter().GetResult())
            {
                host = pipeHost;
                Log("Conectado al servicio NetTime por el pipe; el reloj lo escribe el servicio.");
            }
        }
        catch
        {
            // Service not reachable; fall back to the in-process engine.
        }

        if (host is null)
        {
            try
            {
                pipeHost.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
                // Ignore.
            }

            Log("Servicio no disponible: motor en proceso. Este modo necesita elevacion para escribir el reloj.");

            var store = new ConfigStore();
            var engine = new SyncEngine(useMutex: true, log: Log);
            var config = store.Load();
            engine.SetConfig(config);
            Log($"Config cargada: {config.Servers.Count} servidores, syncFreq={config.SyncFreq}s, warnAdj={config.WarnAdj}s, " +
                $"servidores=[{string.Join(", ", config.Servers.Select(s => s.Hostname))}]");

            try
            {
                engine.Start();
                host = new InProcessSyncHost(engine, store);
            }
            catch (InvalidOperationException)
            {
                // The service may have started between the pipe probe and the mutex check.
                var retry = new PipeSyncHost();
                if (retry.TryConnectAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult())
                {
                    host = retry;
                    engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                else
                {
                    engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    Log("No se pudo arrancar el motor: otro NetTime ya corre y el servicio no responde.");
                    MessageBox.Show(
                        "Could not start NetTime: another NetTime server is already running, but the service is not reachable.",
                        "NetTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
        }

        Application.Run(new MainForm(host, minimized));
    }
}
