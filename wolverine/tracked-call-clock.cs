// A tracked session misses all that an invoked message caused, when the application's clock is ahead of the machine's.
// So "nothing else happened" passes whatever happened. No database.
#:property PublishAot=false
#:project ../shared
#:package Microsoft.Extensions.TimeProvider.Testing
#:package WolverineFx
#:package WolverineFx.RuntimeCompilation

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Wolverine;
using Wolverine.Tracking;

foreach (var days in new[] { -1, 1 })
{
    using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
    {
        opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(Handlers));
        opts.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(days)));
    }).StartAsync();

    foreach (var how in new[] { "invoked", "published" })
    {
        var session = await host.TrackActivity().IgnoreEnvelopesFromBeforeTheSession().ExecuteAndWaitAsync((Func<IMessageContext, Task>)(async bus =>
        {
            if (how == "invoked") await bus.InvokeAsync(new First()); else await bus.PublishAsync(new First());
        }));
        var seen = session.Executed.MessagesOf<Second>().Any();
        var (what, saw) = ($"the app's clock a day {(days < 0 ? "behind" : "ahead")}, a message {how}", seen ? "its cascaded message is in the session" : "its cascaded message is not in the session");
        if (days > 0 && how == "invoked") Check.Expect(what, seen, saw);
        else Check.Compare(what, seen, saw);

        // What the session didn't wait for must not end up in the next one
        await Task.Delay(500);
    }
}

return Check.Result();

public record First;
public record Second;

public static class Handlers
{
    public static Second Handle(First _) => new();
    public static void Handle(Second _) { }
}
