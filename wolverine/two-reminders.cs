// An actor's handler that changes two reminders always fails on Marten: 42601, "cannot insert multiple commands into a prepared statement".
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Actors
#:package WolverineFx.Marten
#:package WolverineFx.RuntimeCompilation

using JasperFx.Resources;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.Actors;
using Wolverine.Marten;
using Wolverine.Postgresql;

await using var postgres = await Check.PostgresAsync();
await using var database = NpgsqlDataSource.Create(postgres.GetConnectionString());
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Durability.Mode = DurabilityMode.Solo;
    opts.Discovery.DisableConventionalDiscovery().IncludeType<Tab>().IncludeType<Watched>();
    opts.Services.AddMarten(m =>
    {
        m.Connection(postgres.GetConnectionString());
        m.DatabaseSchemaName = "repro";
    }).IntegrateWithWolverine(x => x.MessageStorageSchemaName = "repro");
    opts.UseActors(actors => actors.GlobalPartitioned(t => t.UseShardedPostgresqlQueues("repro", 4)));
    opts.Services.AddResourceSetupOnStartup();
}).StartAsync();

var id = Guid.NewGuid();
var saw = await SendAsync(new Open(id, 1), "tab", id, "reminder 1");
Check.Compare("a handler that sets one reminder", saw.Kept == "reminder 1", saw.Text);

saw = await SendAsync(new Swap(id), "tab", id, "reminder 2");
Check.Expect("a handler that cancels one reminder and sets another", saw.Kept == "reminder 2", saw.Text);

id = Guid.NewGuid();
saw = await SendAsync(new Open(id, 2), "tab", id, "reminder 1, reminder 2");
Check.Expect("a handler that sets two reminders", saw.Kept == "reminder 1, reminder 2", saw.Text);

id = Guid.NewGuid();
saw = await SendAsync(new Watch(id), "watched", id, "reminder 1, standing");
Check.Expect("a handler that sets one, and creates an actor with an [ActorReminder]", saw.Kept == "reminder 1, standing", saw.Text);
return Check.Result();

async Task<(string Kept, string Text)> SendAsync(object message, string actor, Guid actorId, string expected)
{
    var before = await DeadAsync();
    await host.MessageBus().SendAsync(message);
    var kept = "";
    string[] dead = [];
    await Check.UntilAsync(async () =>
    {
        var reminders = await host.Services.GetRequiredService<IActorRegistry>().RemindersAsync(new Uri($"actor://{actor}/{actorId}"));
        kept = string.Join(", ", reminders.Select(x => x.Name).Order());
        dead = [.. (await DeadAsync()).Skip(before.Length)];
        return kept == expected || dead.Length > 0;
    }, 40);
    return (kept, $"kept {(kept == "" ? "none" : kept)}{(dead.Length == 0 ? "" : $", dead letter {dead[0]}")}");
}

async Task<string[]> DeadAsync()
{
    await using var reader = await database.CreateCommand("select exception_message from repro.wolverine_dead_letters order by sent_at").ExecuteReaderAsync();
    List<string> found = [];
    while (await reader.ReadAsync()) found.Add(reader.GetString(0).Split('\n').LastOrDefault(x => x.Contains("42601"))?.Trim() ?? reader.GetString(0));
    return [.. found];
}

public record Open(Guid TabId, int Count);
public record Swap(Guid TabId);
public record Watch(Guid WatchedId);
public record Remind;
public record RemindWatched;
public record Opened(Guid Id);
public record Swapped;

[Actor("tab")]
public class Tab : EventSourcedActor
{
    public Guid Id { get; set; }

    public Opened Start(Open command)
    {
        for (var no = 1; no <= command.Count; no++) ScheduleReminder($"reminder {no}", new Remind(), TimeSpan.FromHours(1));
        return new Opened(command.TabId);
    }

    public Swapped Handle(Swap command)
    {
        CancelReminder("reminder 1");
        ScheduleReminder("reminder 2", new Remind(), TimeSpan.FromHours(1));
        return new Swapped();
    }

    public void Handle(Remind reminder) { }
    public void Apply(Opened e) => Id = e.Id;
    public void Apply(Swapped e) { }
}

[Actor("watched"), ActorReminder("standing", typeof(RemindWatched), IntervalSeconds = 3600)]
public class Watched : EventSourcedActor
{
    public Guid Id { get; set; }

    public Opened Start(Watch command)
    {
        ScheduleReminder("reminder 1", new RemindWatched(), TimeSpan.FromHours(1));
        return new Opened(command.WatchedId);
    }

    public void Handle(RemindWatched reminder) { }
    public void Apply(Opened e) => Id = e.Id;
}
