using KeepTomorrow.Lock;
using KeepTomorrow.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

if (args is ["install" or "uninstall"]) return Installer.Run(args[0]);

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = Protocol.ServiceName);
builder.Services.AddSingleton(_ => new ServerClock());
builder.Services.AddSingleton(services => Server.Client(services.GetRequiredService<ServerClock>()));
builder.Services.AddSingleton<LockStore>();
builder.Services.AddSingleton<SafetyNet>();
builder.Services.AddSingleton<Api>();
builder.Services.AddSingleton<Alerts>();
builder.Services.AddSingleton<WindowsLock>();
builder.Services.AddSingleton(services => new Lists(services.GetRequiredService<LockStore>().CreateFolder(), services.GetRequiredService<HttpClient>()));
builder.Services.AddHostedService<FilterService>();
builder.Services.AddHostedService<PipeServer>();
builder.Services.AddHostedService<AlertJob>();
builder.Services.AddHostedService<ListUpdateJob>();
builder.Services.AddHostedService<AppUpdates>();
builder.Services.AddHostedService<BypassApps>();
var host = builder.Build();
// A job that fails stops the service cleanly, which Windows doesn't count as a failure. Ending with an error
// instead has Windows restart it (Installer sets that up).
host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
{
    if (host.Services.GetServices<IHostedService>().Any(job => job is BackgroundService { ExecuteTask.IsFaulted: true })) Environment.Exit(1);
});
host.Run();
return 0;
