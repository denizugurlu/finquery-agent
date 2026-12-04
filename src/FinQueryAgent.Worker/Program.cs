using FinQueryAgent.Application;
using FinQueryAgent.Infrastructure;
using FinQueryAgent.Worker;

EnvFileLoader.LoadFromRepoRoot();

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

using IHost host = builder.Build();
await host.RunAsync();