// Messages that a middleware's Before returns are dropped when the middleware also has a Finally. No database.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx
#:package WolverineFx.RuntimeCompilation

using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;

using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Discovery.DisableConventionalDiscovery().IncludeType<Handlers>();
    opts.Policies.ForMessagesOfType<IPlain>().AddMiddleware(typeof(WithoutFinally));
    opts.Policies.ForMessagesOfType<IWrapped>().AddMiddleware(typeof(WithFinally));
}).StartAsync();

foreach (var stop in new[] { true, false })
{
    var way = stop ? "Stop" : "Continue";
    var log = await InvokeAsync(new Plain(stop));
    Check.Compare($"Before alone, with {way}", log.Contains("message from Before handled"), log);
    log = await InvokeAsync(new Wrapped(stop));
    Check.Expect($"Before and Finally, with {way}", log.Contains("message from Before handled"), log);
}

return Check.Result();

async Task<string> InvokeAsync(object message)
{
    Handlers.Log.Clear();
    await host.MessageBus().InvokeAsync(message);
    await Check.UntilAsync(() => Handlers.Log.Any(x => x.StartsWith("message")), 2);
    return string.Join(", ", Handlers.Log);
}

public interface IPlain { bool Stop { get; } }
public interface IWrapped { bool Stop { get; } }
public record Plain(bool Stop) : IPlain;
public record Wrapped(bool Stop) : IWrapped;
public record Told(string By);

public static class WithoutFinally
{
    public static (HandlerContinuation, OutgoingMessages) Before(IPlain message) =>
        (message.Stop ? HandlerContinuation.Stop : HandlerContinuation.Continue, [new Told("Before")]);
}

public static class WithFinally
{
    public static (HandlerContinuation, OutgoingMessages) Before(IWrapped message) =>
        (message.Stop ? HandlerContinuation.Stop : HandlerContinuation.Continue, [new Told("Before")]);

    public static void Finally() => Handlers.Log.Enqueue("Finally ran");
}

public class Handlers
{
    public static readonly ConcurrentQueue<string> Log = new();
    public void Handle(Plain message) => Log.Enqueue("handler ran");
    public void Handle(Wrapped message) => Log.Enqueue("handler ran");
    public void Handle(Told message) => Log.Enqueue($"message from {message.By} handled");
}
