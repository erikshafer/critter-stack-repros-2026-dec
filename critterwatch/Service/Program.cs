using JasperFx.Resources;
using Marten;
using Tallies;
using Wolverine;
using Wolverine.CritterWatch;
using Wolverine.Marten;
using Wolverine.Postgresql;
using Wolverine.Runtime;

// One node of a service that CritterWatch watches: <its name> <connection> <"own" for Wolverine's own timings, or "short">
// It reads commands from its input: "start <ids>", "add <first number> <count> <apart, ms> <ids>" and "stop"
if (args is not [var name, var connection, var timing]) throw new ArgumentException("Three arguments are needed");

var output = Console.Out;
Console.SetOut(TextWriter.Null); // Setting up the tables writes their SQL to the console

using var host = Host.CreateDefaultBuilder().UseEnvironment("Development")
    .ConfigureLogging(logging => logging.ClearProviders().SetMinimumLevel(LogLevel.Warning).AddConsole(x => x.LogToStandardErrorThreshold = LogLevel.Trace))
    .UseWolverine(opts =>
    {
        opts.ServiceName = "tallies";
        if (timing == "short")
        {
            opts.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
            opts.Durability.CheckAssignmentPeriod = TimeSpan.FromSeconds(1);
            opts.Durability.NodeReassignmentPollingTime = TimeSpan.FromSeconds(1);
        }

        opts.Services.AddSingleton(new NodeName(name));
        opts.Services.AddMarten(m =>
        {
            m.Connection(connection);
            m.DatabaseSchemaName = "tallies";
        }).IntegrateWithWolverine(x => x.MessageStorageSchemaName = "tallies");
        opts.UseActors(actors => actors.GlobalPartitioned(t => t.UseShardedPostgresqlQueues("tallies", 4)));
        opts.Policies.AutoApplyTransactions();
        opts.AddCritterWatchMonitoring(new Uri("postgresql://critterwatch"), new Uri("postgresql://tallies-control"));
        opts.Services.AddResourceSetupOnStartup();
    }).Build();

await host.StartAsync();
output.WriteLine(host.Services.GetRequiredService<IWolverineRuntime>().DurabilitySettings.AssignedNodeNumber);

// A closed input means that the repro is gone
while (await Console.In.ReadLineAsync() is { } line && line != "stop")
{
    var words = line.Split(' ');
    if (words[0] == "start")
        foreach (var id in words[1..]) await host.MessageBus().SendAsync(new StartTally(Guid.Parse(id)));
    else _ = Task.Run(() => AddAsync(int.Parse(words[1]), int.Parse(words[2]), int.Parse(words[3]), [.. words[4..].Select(Guid.Parse)]));
}

await host.StopAsync();

async Task AddAsync(int first, int count, int apart, Guid[] ids)
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(apart));
    for (var no = first; no < first + count; no++)
    {
        foreach (var id in ids) await host.MessageBus().SendAsync(new Add(id, no));
        await timer.WaitForNextTickAsync();
    }
}
