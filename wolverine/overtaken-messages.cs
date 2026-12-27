// With global partitioning over PostgreSQL queues, a slot's new owner handles new messages before the ones that wait in the slot's queue.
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
var one = await StartAsync("one");
var two = await StartAsync("two");
string[] Slots(IHost host) => [.. host.Services.GetRequiredService<IWolverineRuntime>().Endpoints.ActiveListeners()
    .Select(x => x.Uri.ToString()).Where(x => x.StartsWith("postgresql://repro"))];
if (!await Check.UntilAsync(() => Slots(one).Length == 1 && Slots(two).Length == 1, 90)) throw new TimeoutException("The nodes never shared the slots");

var (late, saw) = await SendAsync(300, stop: false);
Check.Compare("the messages of one group stay in order while both nodes run", late == 0, saw);

(late, saw) = await SendAsync(1500, stop: true);
Check.Expect("they stay in order when the node that has their slot stops cleanly", late == 0, saw);
await two.StopAsync();
return Check.Result();

// One sender on the second node, and a group whose messages the first node handles
async Task<(int Late, string Saw)> SendAsync(int count, bool stop)
{
    Guid group;
    do
    {
        group = Guid.NewGuid();
        await two.MessageBus().PublishAsync(new Step(group, 0));
        if (!await Check.UntilAsync(() => StepHandler.Handled.Any(x => x.Group == group), 60)) throw new TimeoutException("A message was never handled");
    } while (StepHandler.Handled.Last(x => x.Group == group).Node != "one");

    var stopping = stop ? one.StopAsync() : Task.CompletedTask;
    for (var no = 1; no <= count; no++)
    {
        await two.MessageBus().PublishAsync(new Step(group, no));
        await Task.Delay(5);
    }

    await stopping;
    await Check.UntilAsync(() => StepHandler.Handled.Count(x => x.Group == group) == count + 1, 120);
    var (highest, late, first, handled) = (0, 0, "", 0);
    foreach (var (_, no, _) in StepHandler.Handled.Where(x => x.Group == group))
    {
        handled++;
        if (no < highest && late++ == 0) first = $", the first of them {no} after {highest}";
        highest = Math.Max(highest, no);
    }

    return (late, $"{late} of {handled} handled after a later one{first}");
}

Task<IHost> StartAsync(string name) => Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Durability.Mode = DurabilityMode.Balanced;
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(StepHandler));
    opts.Services.AddSingleton(new Node(name));
    opts.PersistMessagesWithPostgresql(postgres.GetConnectionString(), "repro").EnableMessageTransport(t => t.TransportSchemaName("repro_queues").AutoProvision());
    opts.Services.AddResourceSetupOnStartup();
    opts.MessagePartitioning.ByMessage<Step>(x => x.Group.ToString()).GlobalPartitioned(topology =>
    {
        topology.UseShardedPostgresqlQueues("repro", 2);
        topology.Message<Step>();
    });
}).StartAsync();

public record Node(string Name);

public record Step(Guid Group, int No);

public static class StepHandler
{
    public static readonly ConcurrentQueue<(Guid Group, int No, string Node)> Handled = new();

    public static void Handle(Step step, Node node) => Handled.Enqueue((step.Group, step.No, node.Name));
}
