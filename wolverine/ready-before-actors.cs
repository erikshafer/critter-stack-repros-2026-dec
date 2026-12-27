// The health checks say Healthy long before a sharded actor can take a message, since no slot has an owner yet.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Actors
#:package WolverineFx.HealthChecks
#:package WolverineFx.Postgresql
#:package WolverineFx.RuntimeCompilation

using System.Diagnostics;
using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Actors;
using Wolverine.HealthChecks;
using Wolverine.Postgresql;

await using var postgres = await Check.PostgresAsync();
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.ServiceName = "repro";
    opts.Discovery.DisableConventionalDiscovery().IncludeType<Tally>();
    opts.PersistMessagesWithPostgresql(postgres.GetConnectionString(), "repro")
        .EnableMessageTransport(x => x.AutoProvision());
    opts.UseActors(x => x.GlobalPartitioned(t => t.UseShardedPostgresqlQueues("tally", 4)));
    opts.Services.AddResourceSetupOnStartup();
    opts.Services.AddHealthChecks().AddWolverine().AddWolverineListeners().AddWolverineTransports();
}).StartAsync();

var clock = Stopwatch.StartNew();
await host.MessageBus().PublishAsync(new Open(Guid.NewGuid()));

// Asked every 100 ms until the actor has its message: at what time does Wolverine first call itself healthy?
var health = host.Services.GetRequiredService<HealthCheckService>();
TimeSpan? healthy = null;
await Check.UntilAsync(async () =>
{
    if (healthy == null && (await health.CheckHealthAsync()).Status == HealthStatus.Healthy) healthy = clock.Elapsed;
    return Tally.Handled;
}, 90);
var handled = clock.Elapsed;
var gap = handled - (healthy ?? handled);
Check.Compare("the actor gets its message in the end", Tally.Handled, $"after {handled.TotalSeconds:0.0} s");
Check.Expect("the health checks don't say Healthy before an actor can take a message", gap < TimeSpan.FromSeconds(2), healthy == null ? "never Healthy before it" : $"Healthy after {healthy.Value.TotalSeconds:0.0} s");
return Check.Result();

public record Open(Guid TallyId);

[Actor("tally")]
public class Tally : Actor
{
    public static volatile bool Handled;
    public Guid Id { get; set; }
    public static Tally Start(Open message)
    {
        Handled = true;
        return new Tally { Id = message.TallyId };
    }
}
