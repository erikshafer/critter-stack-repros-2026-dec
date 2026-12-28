// The leader's process stands still without ending, so PostgreSQL keeps its leadership lock and no other node can lead. The leader's slots
// get no new owner, and neither do those of a node that dies meanwhile. It takes about a minute, and needs Linux or macOS for `kill -STOP`.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Actors
#:package WolverineFx.Postgresql
#:package WolverineFx.RuntimeCompilation

using System.Diagnostics;
using System.Reflection;
using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.Actors;
using Wolverine.Postgresql;
using Wolverine.Runtime;

// The nodes are processes of their own, since a node can only stand still with its whole process. They run this same program
if (args is ["node", var name, var cluster, var database]) return await Node.RunAsync(name, cluster, database);

if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("It freezes processes with kill -STOP, which Windows doesn't have");

const int wait = 30;
await using var postgres = await Check.PostgresAsync();
await using var data = NpgsqlDataSource.Create(postgres.GetConnectionString());
await using (var command = data.CreateCommand("create table handled (cluster text, node text, actor uuid, no int, at timestamptz default clock_timestamp()); create table logged (cluster text, node text, line text, at timestamptz default clock_timestamp())"))
    await command.ExecuteNonQueryAsync();

// Each of these two clusters loses two of its three nodes. Only in the second does a leader stand still
await Task.WhenAll(WithoutAFrozenLeaderAsync("works"), WithAFrozenLeaderAsync("frozen"));
return Check.Result();

async Task WithoutAFrozenLeaderAsync(string cluster)
{
    await using var nodes = await Cluster.StartAsync(data, postgres.GetConnectionString(), cluster);
    var (leader, second, third) = await nodes.SharedAsync();

    nodes.Freeze(second);
    var after = await nodes.AnswerAsync(third, [second], wait);
    Check.Compare("when a node that doesn't lead stands still, another takes its actors over", after[0] < wait, Text(after[0]));
    nodes.Kill(second);

    nodes.Kill(leader);
    after = await nodes.AnswerAsync(third, [leader], wait);
    Check.Compare("when the leader is killed, another takes its actors over", after[0] < wait, Text(after[0]));
}

async Task WithAFrozenLeaderAsync(string cluster)
{
    await using var nodes = await Cluster.StartAsync(data, postgres.GetConnectionString(), cluster);
    var (leader, second, third) = await nodes.SharedAsync();

    var began = DateTimeOffset.UtcNow;
    nodes.Freeze(leader);
    nodes.Kill(second);
    var after = await nodes.AnswerAsync(third, [leader, second], wait);
    var logged = await nodes.LoggedAsync(third, began);

    nodes.GoOn(leader);
    var clock = Stopwatch.StartNew();
    await Check.UntilAsync(async () => await nodes.HandledAsync() == 2, 60);
    var end = after.Max() < wait ? "" : $". Once the leader's process went on, all was handled after {clock.Elapsed.TotalSeconds:0.0} s";
    Check.Expect("when the leader stands still, another takes its actors over", after[0] < wait, Text(after[0]) + end);
    Check.Expect("and those of a node that is killed meanwhile", after[1] < wait, Text(after[1]) + end);
    Check.Say($"        The leader was {nodes.Number(leader)}. What {nodes.Number(third)} logged as a warning meanwhile: {(logged == "" ? "nothing" : logged)}");
}

string Text(double seconds) => seconds < wait ? $"a message to one was handled after {seconds:0.0} s" : $"a message to one waited for all of the {wait} s";

/// <summary>Three nodes that share the slots of one kind of actor</summary>
public sealed class Cluster(NpgsqlDataSource data, string cluster) : IAsyncDisposable
{
    private readonly Dictionary<string, Child> _nodes = [];
    private readonly Dictionary<string, Guid> _actors = [];

    public static async Task<Cluster> StartAsync(NpgsqlDataSource data, string connection, string name)
    {
        var made = new Cluster(data, name);

        // The first one alone at first: it sets up the tables, and it leads
        foreach (var node in (string[])["one", "two", "three"])
            made._nodes[node] = await Child.StartAsync(Assembly.GetEntryAssembly()!.Location, "node", node, name, connection);
        return made;
    }

    /// <summary>Waits until each node has two of the six slots, finds an actor in each, and says which node leads</summary>
    public async Task<(string Leader, string Second, string Third)> SharedAsync()
    {
        var shared = await Check.UntilAsync(async () => await ReadAsync<long>(
            $"select count(*) from (select node_id from {cluster}.wolverine_node_assignments where id like '%tally%' group by node_id having count(*) = 2) as x") == 3, 90);
        if (!shared) throw new TimeoutException("The nodes never shared the slots");

        while (_actors.Count < 3)
        {
            var actor = Guid.NewGuid();
            _nodes["one"].Tell($"{actor} 0");
            string? node = null;
            await Check.UntilAsync(async () => (node = await ReadAsync<string>($"select node from handled where actor = '{actor}'")) != null, 30);
            _actors.TryAdd(node ?? throw new TimeoutException("A message was never handled"), actor);
        }

        var number = await ReadAsync<int>($"select n.node_number from {cluster}.wolverine_nodes n join {cluster}.wolverine_node_assignments a on a.node_id = n.id where a.id like 'wolverine://leader%'");
        var leader = _nodes.Single(x => x.Value.Ready.Split(' ')[0] == $"{number}").Key;
        var others = _nodes.Keys.Where(x => x != leader).ToArray();
        return (leader, others[0], others[1]);
    }

    /// <summary>Sends a message to the actor that each of these nodes had, and gives the seconds until it was handled</summary>
    public async Task<double[]> AnswerAsync(string from, string[] lost, int seconds)
    {
        var clock = Stopwatch.StartNew();
        foreach (var node in lost) _nodes[from].Tell($"{_actors[node]} 1");
        return await Task.WhenAll(lost.Select(async node =>
        {
            var handled = await Check.UntilAsync(async () => await ReadAsync<long>($"select count(*) from handled where actor = '{_actors[node]}' and no = 1") > 0, seconds);
            return handled ? clock.Elapsed.TotalSeconds : seconds;
        }));
    }

    public Task<long> HandledAsync() => ReadAsync<long>($"select count(distinct actor) from handled where cluster = '{cluster}' and no = 1");

    /// <summary>The start of each line that a node logged since then, up to the details</summary>
    public async Task<string> LoggedAsync(string node, DateTimeOffset since) =>
        await ReadAsync<string>($"select string_agg(split_part(line, ' after ', 1), ', ' order by at) from logged where cluster = '{cluster}' and node = '{node}' and at > '{since:O}'") ?? "";

    /// <summary>What Wolverine calls the node in its log</summary>
    public string Number(string node) => $"node number {_nodes[node].Ready.Split(' ')[0]}";

    public void Freeze(string node) => Signal(node, "-STOP");
    public void GoOn(string node) => Signal(node, "-CONT");
    public void Kill(string node) => _nodes[node].Kill();

    private void Signal(string node, string signal)
    {
        using var kill = Process.Start("kill", [signal, _nodes[node].Ready.Split(' ')[1]]);
        kill.WaitForExit();
        if (kill.ExitCode != 0) throw new InvalidOperationException($"kill {signal} failed");
    }

    private async Task<T?> ReadAsync<T>(string sql)
    {
        await using var command = data.CreateCommand(sql);
        return await command.ExecuteScalarAsync() is T value ? value : default;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var node in _nodes.Values) await node.DisposeAsync();
    }
}

public record Node(string Name, string Cluster, NpgsqlDataSource Data)
{
    /// <summary>One node: it writes its number and its process id once it runs, and sends the messages that it reads from its input</summary>
    public static async Task<int> RunAsync(string name, string cluster, string connection)
    {
        var output = Console.Out;
        Console.SetOut(TextWriter.Null); // Setting up the tables writes their SQL to the console
        await using var data = NpgsqlDataSource.Create(connection);
        var node = new Node(name, cluster, data);
        using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders().AddProvider(new Logged(node))).UseWolverine(opts =>
        {
            opts.ServiceName = cluster;
            opts.Durability.Mode = DurabilityMode.Balanced;
            opts.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
            opts.Durability.CheckAssignmentPeriod = TimeSpan.FromSeconds(1);
            opts.Durability.StaleNodeTimeout = TimeSpan.FromSeconds(5);
            opts.Discovery.DisableConventionalDiscovery().IncludeType<Tally>();
            opts.Services.AddSingleton(node);
            opts.PersistMessagesWithPostgresql(connection, cluster).EnableMessageTransport(x => x.TransportSchemaName(cluster + "_queues").AutoProvision());
            opts.UseActors(x => x.GlobalPartitioned(t => t.UseShardedPostgresqlQueues("tally", 6)));
            opts.Services.AddResourceSetupOnStartup();
        }).StartAsync();
        output.WriteLine($"{host.Services.GetRequiredService<IWolverineRuntime>().DurabilitySettings.AssignedNodeNumber} {Environment.ProcessId}");

        // A closed input means that the repro is gone
        while (await Console.In.ReadLineAsync() is { } line)
        {
            var words = line.Split(' ');
            await host.MessageBus().PublishAsync(new Add(Guid.Parse(words[0]), int.Parse(words[1])));
        }

        return 0;
    }

    public async Task WriteAsync(string sql, params object[] values)
    {
        await using var command = Data.CreateCommand(sql);
        foreach (var value in (object[])[Cluster, Name, .. values]) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync();
    }
}

public record Add(Guid TallyId, int No);

[Actor("tally")]
public class Tally : Actor
{
    public Guid Id { get; set; }

    public static async Task<Tally> Start(Add message, Node node)
    {
        await node.WriteAsync("insert into handled (cluster, node, actor, no) values ($1, $2, $3, $4)", message.TallyId, message.No);
        return new Tally { Id = message.TallyId };
    }

    public Task Handle(Add message, Node node) => node.WriteAsync("insert into handled (cluster, node, actor, no) values ($1, $2, $3, $4)", message.TallyId, message.No);
}

/// <summary>Keeps a node's warnings and errors where the repro can read them</summary>
public sealed class Logged(Node node) : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => level is >= LogLevel.Warning and < LogLevel.None;

    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(level)) _ = node.WriteAsync("insert into logged (cluster, node, line) values ($1, $2, $3)", formatter(state, exception));
    }

    public void Dispose()
    {
    }
}
