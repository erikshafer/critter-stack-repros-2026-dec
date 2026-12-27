// A node that stops cleanly is ejected as stale while its handler still drains, and another node runs the same message beside it.
// It takes about a minute.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Postgresql
#:package WolverineFx.RuntimeCompilation

using System.Collections.Concurrent;
using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Postgresql;
using Wolverine.Runtime;

await using var postgres = await Check.PostgresAsync();

var saw = await StopWhileWorkingAsync("patient", staleAfter: TimeSpan.FromMinutes(1));
Check.Compare("with a StaleNodeTimeout longer than the drain, the message runs once", saw.Runs == 1, saw.Text);

saw = await StopWhileWorkingAsync("hasty", staleAfter: TimeSpan.FromSeconds(3));
Check.Expect("with one of 3 seconds, the message runs once", saw.Runs == 1, saw.Text);
return Check.Result();

// Twelve seconds of work, well within DrainTimeout's 30, and its node is told to stop while it runs
async Task<(int Runs, string Text)> StopWhileWorkingAsync(string schema, TimeSpan staleAfter)
{
    // The first node is the leader, and a leader that stops is not ejected
    var one = await StartAsync("one", schema, staleAfter);
    if (!await Check.UntilAsync(() => Slots(one) == 2, 60)) throw new TimeoutException("Node one never got the slots");
    var two = await StartAsync("two", schema, staleAfter);
    if (!await Check.UntilAsync(() => Slots(two) == 1, 60)) throw new TimeoutException("Node two never got a slot");

    Guid group;
    do
    {
        group = Guid.NewGuid();
        await one.MessageBus().PublishAsync(new Work(group, 0));
        if (!await Check.UntilAsync(() => WorkHandler.Seen.Any(x => x.Group == group && x.What == "ends"), 60)) throw new TimeoutException("A message was never handled");
    } while (WorkHandler.Seen.Last(x => x.Group == group).Node != "two");

    await one.MessageBus().PublishAsync(new Work(group, 12));
    await Check.UntilAsync(() => WorkHandler.Seen.Any(x => x.Group == group && x.Seconds == 12), 30);
    var stop = DateTimeOffset.UtcNow;
    await two.StopAsync();
    await Task.Delay(TimeSpan.FromSeconds(10));
    var seen = WorkHandler.Seen.Where(x => x.Group == group && x.Seconds == 12).ToArray();
    await one.StopAsync();
    return (seen.Count(x => x.What == "starts"), string.Join(", ", seen.Select(x => $"{x.What} on node {x.Node} at {(x.At - stop).TotalSeconds:+0.0;-0.0} s")));
}

int Slots(IHost host) => host.Services.GetRequiredService<IWolverineRuntime>().Endpoints.ActiveListeners().Count(x => x.Uri.ToString().StartsWith("postgresql://repro"));

Task<IHost> StartAsync(string name, string schema, TimeSpan staleAfter) => Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders())
    .ConfigureServices(x => x.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromMinutes(1))).UseWolverine(opts =>
{
    opts.Durability.Mode = DurabilityMode.Balanced;
    opts.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
    opts.Durability.CheckAssignmentPeriod = TimeSpan.FromSeconds(1);
    opts.Durability.NodeReassignmentPollingTime = TimeSpan.FromSeconds(1);
    opts.Durability.StaleNodeTimeout = staleAfter;
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(WorkHandler));
    opts.Services.AddSingleton(new Node(name));
    opts.PersistMessagesWithPostgresql(postgres.GetConnectionString(), schema).EnableMessageTransport(t => t.TransportSchemaName(schema + "_queues").AutoProvision());
    opts.Services.AddResourceSetupOnStartup();
    opts.MessagePartitioning.ByMessage<Work>(x => x.Group.ToString()).GlobalPartitioned(topology =>
    {
        topology.UseShardedPostgresqlQueues("repro", 2);
        topology.Message<Work>();
    });
}).StartAsync();

public record Node(string Name);

public record Work(Guid Group, int Seconds);

public static class WorkHandler
{
    public static readonly ConcurrentQueue<(Guid Group, int Seconds, string Node, string What, DateTimeOffset At)> Seen = new();

    public static async Task Handle(Work work, Node node)
    {
        Seen.Enqueue((work.Group, work.Seconds, node.Name, "starts", DateTimeOffset.UtcNow));
        await Task.Delay(TimeSpan.FromSeconds(work.Seconds));
        Seen.Enqueue((work.Group, work.Seconds, node.Name, "ends", DateTimeOffset.UtcNow));
    }
}
