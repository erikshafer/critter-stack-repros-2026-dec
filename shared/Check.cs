using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

/// <summary>
/// What every repro says and how it ends. The exit code is 0 when the fault is gone, 1 while it is there, and 2 when a
/// comparison fails, which means that the repro itself, or something else, is broken.
/// </summary>
public static class Check
{
    private static readonly TextWriter Output = Console.Out;
    private static bool _fault, _broken;

    // Setting up tables writes their SQL to the console, so only this class writes there
    static Check() => Console.SetOut(TextWriter.Null);

    public static void Say(string line) => Output.WriteLine(line);

    /// <summary>What should hold, and doesn't while the fault is there.</summary>
    public static void Expect(string what, bool holds, string saw)
    {
        _fault |= !holds;
        Say($"{(holds ? "fixed" : "FAULT")}   {what}: {saw}");
    }

    /// <summary>The same thing without the fault's cause. It has to hold today.</summary>
    public static void Compare(string what, bool holds, string saw)
    {
        _broken |= !holds;
        Say($"{(holds ? "works" : "BROKEN")}{(holds ? "   " : "  ")}{what}: {saw}");
    }

    public static int Result() => _broken ? 2 : _fault ? 1 : 0;

    /// <summary>A PostgreSQL of the repro's own, which goes away with it. A port of one's own survives a restart.</summary>
    public static async Task<PostgreSqlContainer> PostgresAsync(int? port = null)
    {
        _ = Output;
        var builder = new PostgreSqlBuilder("postgres:19.0").WithLogger(NullLogger.Instance);
        if (port is { } fixedPort) builder = builder.WithPortBinding(fixedPort, 5432);
        var container = builder.Build();
        await container.StartAsync();
        return container;
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Waits until something is so, and says whether it came to that.</summary>
    public static async Task<bool> UntilAsync(Func<Task<bool>> done, int seconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            if (await done()) return true;
            await Task.Delay(100);
        }

        return false;
    }

    public static Task<bool> UntilAsync(Func<bool> done, int seconds) => UntilAsync(() => Task.FromResult(done()), seconds);

    /// <summary>Builds a project beside the repro, and gives the path of its program.</summary>
    public static async Task<string> BuildAsync(string project)
    {
        var folder = Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, project);
        var (code, output) = await RunAsync("dotnet", folder, "build", "-getProperty:TargetPath", "-getTargetResult:Build");
        if (code != 0) throw new InvalidOperationException(output);
        return JsonNode.Parse(output[output.IndexOf('{')..(output.LastIndexOf('}') + 1)])!["Properties"]!["TargetPath"]!.GetValue<string>();
    }

    /// <summary>Runs a program to its end, and gives its exit code and all it wrote.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string program, string folder, params string[] args)
    {
        var info = new ProcessStartInfo(program, args) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };

        // With some values of it, and no terminal, the tools' output is cut to nothing
        info.Environment.Remove("TERM");
        using var process = Process.Start(info)!;
        var texts = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, string.Concat(texts));
    }
}

/// <summary>Keeps the warnings and errors that a host logs, for a repro that asks whether anything was said.</summary>
public sealed class Warnings : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Lines { get; } = new();
    public ConcurrentQueue<Exception> Exceptions { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;

    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(level)) return;
        Lines.Enqueue(formatter(state, exception));
        if (exception != null) Exceptions.Enqueue(exception);
    }

    public void Dispose()
    {
    }
}
