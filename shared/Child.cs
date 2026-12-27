using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>A program of a repro that runs beside it, for a repro that stops or kills one. It reads commands from its input, and writes one line when it is ready.</summary>
public sealed class Child : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly TaskCompletionSource<string> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The line that it wrote when it was ready</summary>
    public string Ready { get; private set; } = "";

    private Child(Process process) => _process = process;

    public static async Task<Child> StartAsync(string dll, params string[] args)
    {
        var info = new ProcessStartInfo("dotnet", [dll, .. args])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(dll)!
        };
        var child = new Child(Process.Start(info)!);
        child._process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null) child._ready.TrySetResult(e.Data);
        };
        child._process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            child._errors.Enqueue(e.Data);
            if (child._errors.Count > 30) child._errors.TryDequeue(out string? _);
        };
        child._process.EnableRaisingEvents = true;
        child._process.Exited += (_, _) => child._ready.TrySetException(new InvalidOperationException("It has ended"));
        child._process.BeginOutputReadLine();
        child._process.BeginErrorReadLine();
        try
        {
            child.Ready = await child._ready.Task.WaitAsync(TimeSpan.FromSeconds(120));
            return child;
        }
        catch (Exception e)
        {
            await child.DisposeAsync();
            throw new InvalidOperationException($"{Path.GetFileName(dll)} did not start. {string.Join(Environment.NewLine, child._errors)}", e);
        }
    }

    public void Tell(string line)
    {
        _process.StandardInput.WriteLine(line);
        _process.StandardInput.Flush();
    }

    /// <summary>Waits until it has ended by itself, which it does when it is told to stop</summary>
    public Task EndAsync() => _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));

    public void Kill() => _process.Kill();

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited) _process.Kill();
            await _process.WaitForExitAsync();
        }
        catch (InvalidOperationException)
        {
            // It had already ended
        }

        _process.Dispose();
    }
}
