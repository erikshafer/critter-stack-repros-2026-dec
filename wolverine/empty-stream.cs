// A handler loads something and then returns its stream, and the load fails. With a retry rule that matches, the handler is not run
// again, and the caller gets a stream that ends well with nothing in it. Without the rule it gets the exception. No database.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx
#:package WolverineFx.RuntimeCompilation

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;

const int always = int.MaxValue;
using var plain = await StartAsync(_ => { });
using var retrying = await StartAsync(opts => opts.OnException<TimeoutException>().RetryTimes(3));

var saw = await SaysAsync(plain, StreamAsync, failures: 1);
Check.Compare("StreamAsync, no rule, fails once", saw.StartsWith("TimeoutException"), saw);
saw = await SaysAsync(retrying, StreamAsync, failures: 0);
Check.Compare("StreamAsync, a rule with three retries, doesn't fail", saw.StartsWith("3 of 3 items"), saw);
saw = await SaysAsync(retrying, InvokeAsync, failures: 1);
Check.Compare("InvokeAsync, the same rule, fails once", saw.StartsWith("the answer 3"), saw);
saw = await SaysAsync(retrying, InvokeAsync, always);
Check.Compare("InvokeAsync, the same rule, always fails", saw.StartsWith("TimeoutException"), saw);

// A caller that gets the exception can at least tell a failure from an empty stream
saw = await SaysAsync(retrying, StreamAsync, failures: 1);
Check.Expect("StreamAsync, the same rule, fails once", saw.StartsWith("3 of 3 items") || saw.StartsWith("TimeoutException"), saw);
saw = await SaysAsync(retrying, StreamAsync, always);
Check.Expect("StreamAsync, the same rule, always fails", saw.StartsWith("TimeoutException"), saw);
return Check.Result();

static Task<IHost> StartAsync(Action<WolverineOptions> rules) =>
    Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
    {
        opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(CountHandler));
        rules(opts);
    }).StartAsync();

static async Task<string> SaysAsync(IHost host, Func<IMessageBus, Task<string>> call, int failures)
{
    (CountHandler.Runs, CountHandler.Failures) = (0, failures);
    await using var scope = host.Services.CreateAsyncScope();
    string got;
    try { got = await call(scope.ServiceProvider.GetRequiredService<IMessageBus>()); }
    catch (Exception e) { got = e.GetType().Name; }
    return $"{got}, the handler ran {CountHandler.Runs} time{(CountHandler.Runs == 1 ? "" : "s")}";
}

static async Task<string> StreamAsync(IMessageBus bus)
{
    var got = 0;
    await foreach (var _ in bus.StreamAsync<int>(new CountTo(3))) got++;
    return $"{got} of 3 items and no error";
}

static async Task<string> InvokeAsync(IMessageBus bus) => $"the answer {await bus.InvokeAsync<int>(new LastOf(3))}";

public record CountTo(int Last);
public record LastOf(int Last);

public static class CountHandler
{
    public static int Runs, Failures;

    public static async Task<IAsyncEnumerable<int>> Handle(CountTo request)
    {
        await LoadAsync();
        return NumbersAsync(request.Last);
    }

    public static async Task<int> Handle(LastOf request)
    {
        await LoadAsync();
        return request.Last;
    }

    private static async Task LoadAsync()
    {
        await Task.Yield();
        if (++Runs <= Failures) throw new TimeoutException("the database is away");
    }

    private static async IAsyncEnumerable<int> NumbersAsync(int last)
    {
        for (var i = 1; i <= last; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }
}
