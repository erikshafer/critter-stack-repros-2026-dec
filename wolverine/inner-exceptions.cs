// OnInnerException<T>() and OrInner<T>() look only at the first failure of an AggregateException. Their documentation says "at any
// level of nesting". No database.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx
#:package WolverineFx.RuntimeCompilation

using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;

using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(SaveHandler));
    opts.OnInnerException<TimeoutException>().RetryTimes(3);
    opts.OnException<BadImageFormatException>().OrInner<DivideByZeroException>().RetryTimes(3);
}).StartAsync();

foreach (var (rule, wanted) in new (string, Exception)[] { ("OnInnerException<T>()", new TimeoutException()), ("OrInner<T>()", new DivideByZeroException()) })
{
    var runs = await SendAsync(new Save(new AggregateException(wanted, new ArgumentException())));
    Check.Compare($"{rule}, the exception first of two in an AggregateException", runs == 2, runs == 2 ? "tried again" : "not tried again");
    runs = await SendAsync(new Save(new AggregateException(new ArgumentException(), wanted)));
    Check.Expect($"{rule}, the exception second of two", runs == 2, runs == 2 ? "tried again" : "not tried again");
}

return Check.Result();

async Task<int> SendAsync(Save message)
{
    await host.MessageBus().SendAsync(message);
    await Check.UntilAsync(() => SaveHandler.Runs.GetValueOrDefault(message.Id) == 2, 3);
    return SaveHandler.Runs.GetValueOrDefault(message.Id);
}

public record Save(Exception Failure)
{
    public Guid Id { get; } = Guid.NewGuid();
}

public static class SaveHandler
{
    public static readonly ConcurrentDictionary<Guid, int> Runs = new();

    // Fails the first time only
    public static void Handle(Save message)
    {
        if (Runs.AddOrUpdate(message.Id, 1, (_, runs) => runs + 1) == 1) throw message.Failure;
    }
}
