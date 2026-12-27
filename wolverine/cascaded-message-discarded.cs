// A handler on a durable local queue returns a message while PostgreSQL is away for some seconds. The message is dropped, and the one
// that caused it is marked Handled, so neither is left. It takes about 40 seconds.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Postgresql
#:package WolverineFx.RuntimeCompilation

using JasperFx.Resources;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.Postgresql;

// A port of its own, since a container that is started again would get another one
await using var postgres = await Check.PostgresAsync(Check.FreePort());
var connection = postgres.GetConnectionString();
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(Handlers));
    opts.PersistMessagesWithPostgresql(connection, "repro");
    opts.Policies.UseDurableLocalQueues();
    opts.Policies.AutoApplyTransactions();
    opts.Services.AddResourceSetupOnStartup();
}).StartAsync();

await host.MessageBus().PublishAsync(new Ask(1));
await Handlers.Started.WaitAsync();
Handlers.GoOn.Release();
var answered = await Check.UntilAsync(() => Handlers.Answered == 1, 10);
Check.Compare("the message that a handler returns is handled", answered, $"answered {Handlers.Answered} times");

await host.MessageBus().PublishAsync(new Ask(2));
await Handlers.Started.WaitAsync();
await postgres.StopAsync();
Handlers.GoOn.Release();
await Task.Delay(TimeSpan.FromSeconds(3));
await postgres.StartAsync();

// If the first message is tried again, it may go on at once
Handlers.GoOn.Release(100);
answered = await Check.UntilAsync(() => Handlers.Answered == 2, 25);
Check.Expect("it is handled when PostgreSQL was away for some seconds as the handler ended", answered || await DeadAsync() > 0,
    $"answered {Handlers.Answered - 1} times, dead letters {await DeadAsync()}, the first message is {await StatusAsync()}");
return Check.Result();

async Task<long> DeadAsync() => (long)(await ScalarAsync("select count(*) from repro.wolverine_dead_letters"))!;

async Task<string> StatusAsync() =>
    await ScalarAsync("select string_agg(distinct status, ', ') from repro.wolverine_incoming_envelopes where message_type like '%Ask'") as string ?? "gone";

async Task<object?> ScalarAsync(string sql)
{
    NpgsqlConnection.ClearAllPools();
    await using var database = NpgsqlDataSource.Create(connection);
    return await database.CreateCommand(sql).ExecuteScalarAsync();
}

public record Ask(int Id);
public record Answer(int Id);

public static class Handlers
{
    public static readonly SemaphoreSlim Started = new(0), GoOn = new(0);
    public static int Answered;

    public static async Task<Answer> Handle(Ask ask)
    {
        Started.Release();
        await GoOn.WaitAsync();
        return new Answer(ask.Id);
    }

    public static void Handle(Answer answer) => Interlocked.Increment(ref Answered);
}
