using KeepTomorrow.Lock;
using KeepTomorrow.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

if (args is ["install" or "uninstall"]) return Installer.Run(args[0]);

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = Protocol.ServiceName);
builder.Services.AddSingleton(_ => Server.Client());
builder.Services.AddSingleton<LockStore>();
builder.Services.AddSingleton<Api>();
builder.Services.AddSingleton<Alerts>();
builder.Services.AddSingleton<WindowsLock>();
builder.Services.AddSingleton(services => new Lists(services.GetRequiredService<LockStore>().CreateFolder(), services.GetRequiredService<HttpClient>()));
builder.Services.AddHostedService<FilterService>();
builder.Services.AddHostedService<PipeServer>();
builder.Services.AddHostedService<AlertJob>();
builder.Services.AddHostedService<ListUpdateJob>();
builder.Build().Run();
return 0;
