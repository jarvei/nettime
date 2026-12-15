using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetTime.Core;
using NetTime.Service;

var builder = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options =>
    {
        options.ServiceName = NetTimeConstants.ServiceName;
    })
    .ConfigureServices(services =>
    {
        services.AddSingleton(new ConfigStore());
        services.AddSingleton<SyncEngine>(sp =>
        {
            var store = sp.GetRequiredService<ConfigStore>();
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("NetTime.Engine");
            var engine = new SyncEngine(
                useMutex: true,
                log: message => logger.LogInformation("{Message}", message));
            engine.SetConfig(store.Load());
            return engine;
        });
        services.AddHostedService<NetTimeWorker>();
    });

await builder.Build().RunAsync();
