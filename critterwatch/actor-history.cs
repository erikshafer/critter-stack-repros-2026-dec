// After a node stops cleanly, CritterWatch's history of an actor misses about the last five seconds of messages that the node handled,
// and does not say that it is partial. When the node had nothing to do in those seconds, nothing is missing, so this stops up to four
// nodes, one after another. It takes one to three minutes.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Postgresql

using System.Text.Json;
using Npgsql;

const int Messages = 120;
var service = await Check.BuildAsync("Service");
var console = await Check.BuildAsync("Console");
await using var postgres = await Check.PostgresAsync();
var (connection, port) = (postgres.GetConnectionString(), Check.FreePort());
await using var database = NpgsqlDataSource.Create(connection);
using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/api/critterwatch/") };
var started = 0;
var (node, next) = (await StartAsync(), await StartAsync());
await using var watching = await Child.StartAsync(console, connection, $"{port}");

try
{
    var ids = await TalliesAsync(node.Name);
    next.Process.Tell($"add 2 {Messages - 1} 100 {string.Join(' ', ids)}");
    var (complete, saw) = await CompareAsync(ids);
    Check.Compare("the history has every message while both nodes run", complete, saw);

    for (var stop = 1; stop <= 4 && complete; stop++)
    {
        ids = await TalliesAsync(node.Name);
        next.Process.Tell($"add 2 {Messages - 1} 100 {string.Join(' ', ids)}");

        // Stopped while it handles them
        await Check.UntilAsync(async () => (await HandledAsync(ids[0])).Length > Messages / 3, 60);
        node.Process.Tell("stop");
        await node.Process.EndAsync();
        (complete, saw) = await CompareAsync(ids);
        saw = $"stop {stop}: {saw}";
        await node.Process.DisposeAsync();
        (node, next) = (next, await StartAsync());
    }

    Check.Expect("the history has every message after a clean stop, or says that it is partial", complete, saw);
    return Check.Result();
}
finally
{
    await node.Process.DisposeAsync();
    await next.Process.DisposeAsync();
}

async Task<(string Name, Child Process)> StartAsync()
{
    var name = $"node{++started}";
    return (name, await Child.StartAsync(service, name, connection, "short"));
}

// New actors, four of those that live on one node
async Task<Guid[]> TalliesAsync(string on)
{
    for (var tries = 0; tries < 10; tries++)
    {
        var made = Enumerable.Range(0, 24).Select(_ => Guid.NewGuid()).ToArray();
        node.Process.Tell($"start {string.Join(' ', made)}");
        Dictionary<Guid, string> nodes = [];
        await Check.UntilAsync(async () => (nodes = await NodesAsync(made)).Count == made.Length, 60);
        var here = nodes.Where(x => x.Value == on).Select(x => x.Key).Take(4).ToArray();
        if (here.Length == 4) return here;
        await Task.Delay(2000); // The slots are not shared yet
    }

    throw new TimeoutException($"{on} never had four actors");
}

async Task<Dictionary<Guid, string>> NodesAsync(Guid[] tallies)
{
    await using var command = database.CreateCommand("select stream_id, data ->> 'Node' from tallies.mt_events where type = 'tally_started' and stream_id = any($1)");
    command.Parameters.AddWithValue(tallies);
    await using var reader = await command.ExecuteReaderAsync();
    Dictionary<Guid, string> nodes = [];
    while (await reader.ReadAsync()) nodes[reader.GetGuid(0)] = reader.GetString(1);
    return nodes;
}

async Task<string[]> HandledAsync(Guid tally)
{
    await using var command = database.CreateCommand("select data ->> 'Node' from tallies.mt_events where type = 'added' and stream_id = $1 order by version");
    command.Parameters.AddWithValue(tally);
    await using var reader = await command.ExecuteReaderAsync();
    List<string> nodes = [];
    while (await reader.ReadAsync()) nodes.Add(reader.GetString(0));
    return [.. nodes];
}

// Whether each actor's history has as many messages as its stream has events, once it has had 15 seconds to get there
async Task<(bool Complete, string Saw)> CompareAsync(Guid[] tallies)
{
    foreach (var tally in tallies)
        if (!await Check.UntilAsync(async () => (await HandledAsync(tally)).Length == Messages - 1, 120)) throw new TimeoutException("Not every message was handled");

    var saw = "";
    var complete = await Check.UntilAsync(async () =>
    {
        saw = $"all {Messages - 1} messages of {tallies.Length} actors";
        foreach (var tally in tallies)
        {
            var (count, partial) = await HistoryAsync(tally);
            if (count == Messages - 1 || partial) continue;
            saw = $"{count} of {Messages - 1} messages of an actor, partial {partial}";
            return false;
        }

        return true;
    }, 15);
    return (complete, saw);
}

async Task<(int Count, bool Partial)> HistoryAsync(Guid tally)
{
    using var json = JsonDocument.Parse(await http.GetStringAsync($"services/tallies/actors/history?uri=actor://tally/{tally}"));
    if (json.RootElement.GetProperty("value") is not { ValueKind: JsonValueKind.Object } value) return (0, false);
    return (value.GetProperty("entries").EnumerateArray().Count(x => x.GetProperty("summary").GetString() == "Handled Add"), value.GetProperty("partial").GetBoolean());
}
