// A handler on an event-sourced actor returns an IAsyncEnumerable<int>, for a caller's StreamAsync<int>. Wolverine takes the stream
// itself for one event and appends it, so the caller gets a serializer's error that names neither the actor nor what it did wrong.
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
using Wolverine;
using Wolverine.Actors;
using Wolverine.Marten;
using Wolverine.Postgresql;

await using var postgres = await Check.PostgresAsync();
using (var host = await StartAsync("tally", typeof(Tally), typeof(CountHandler)))
{
    var saw = await StreamAsync(host, new Count(3));
    Check.Compare("an ordinary handler that returns a stream", saw == "3 of 3 items", saw);

    var id = Guid.NewGuid();
    await host.MessageBus().SendAsync(new StartTally(id));
    await Check.UntilAsync(async () => await EventsAsync(host, id) == 1, 60);
    await host.MessageBus().SendAsync(new AddOne(id));
    await Check.UntilAsync(async () => await EventsAsync(host, id) == 2, 10);
    var events = await EventsAsync(host, id);
    Check.Compare("an actor's handler that returns an event", events == 2, $"{events} of 2 events saved");
    await host.StopAsync();
}

// In a host of its own, since a refusal may well come at the start. Any error that isn't the serializer's, and that names the actor, is one
var (fixedNow, how) = await FromAnActorAsync();
Check.Expect("an actor's handler that returns a stream", fixedNow, how);
return Check.Result();

async Task<(bool Fixed, string Saw)> FromAnActorAsync()
{
    var started = false;
    try
    {
        using var host = await StartAsync("counter", typeof(Counter));
        var id = Guid.NewGuid();
        await host.MessageBus().SendAsync(new StartCounter(id));
        started = await Check.UntilAsync(async () => await EventsAsync(host, id) == 1, 60);
        var saw = await StreamAsync(host, new CountFrom(id));
        return (saw == "3 of 3 items", saw);
    }
    catch (Exception e)
    {
        var all = new List<Exception>();
        for (var next = e; next != null; next = next.InnerException) all.Add(next);
        var refused = !all.Any(x => x is NotSupportedException)
            && all.Any(x => x.Message.Contains(nameof(Counter)) && (started || x.Message.Contains("IAsyncEnumerable")));
        return (refused, $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
    }
}

Task<IHost> StartAsync(string name, params Type[] handlers) =>
    Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
    {
        opts.Durability.Mode = DurabilityMode.Solo;
        opts.Discovery.DisableConventionalDiscovery();
        foreach (var type in handlers) opts.Discovery.IncludeType(type);
        opts.UseActors(x => x.GlobalPartitioned(t => t.UseShardedPostgresqlQueues(name, 2)));
        opts.Services.AddMarten(m =>
        {
            m.Connection(postgres.GetConnectionString());
            m.DatabaseSchemaName = name;
        }).IntegrateWithWolverine();
        opts.Services.AddResourceSetupOnStartup();
    }).StartAsync();

static async Task<string> StreamAsync(IHost host, object message)
{
    await using var scope = host.Services.CreateAsyncScope();
    var got = 0;
    await foreach (var _ in scope.ServiceProvider.GetRequiredService<IMessageBus>().StreamAsync<int>(message)) got++;
    return $"{got} of 3 items";
}

static async Task<int> EventsAsync(IHost host, Guid id)
{
    await using var session = host.Services.GetRequiredService<IDocumentStore>().QuerySession();
    return (await session.Events.FetchStreamAsync(id)).Count;
}

public record Count(int Last);
public record StartTally(Guid TallyId);
public record AddOne(Guid TallyId);
public record TallyStarted(Guid Id);
public record OneAdded;
public record StartCounter(Guid CounterId);
public record CountFrom(Guid CounterId);
public record CounterStarted(Guid Id);

public static class CountHandler
{
    public static async IAsyncEnumerable<int> Handle(Count request)
    {
        for (var i = 1; i <= request.Last; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }
}

[Actor("tally")]
public class Tally : EventSourcedActor
{
    public Guid Id { get; set; }
    public static TallyStarted Start(StartTally command) => new(command.TallyId);
    public OneAdded Handle(AddOne command) => new();
    public void Apply(TallyStarted e) => Id = e.Id;
}

[Actor("counter")]
public class Counter : EventSourcedActor
{
    public Guid Id { get; set; }
    public static CounterStarted Start(StartCounter command) => new(command.CounterId);

    public async IAsyncEnumerable<int> Handle(CountFrom command)
    {
        for (var i = 1; i <= 3; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }

    public void Apply(CounterStarted e) => Id = e.Id;
}
