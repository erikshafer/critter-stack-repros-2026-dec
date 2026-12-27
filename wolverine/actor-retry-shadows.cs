// An application's rule is to retry a ConcurrencyException five times. An actor's own rule, one retry, comes before it, and the
// application's rule is never asked: a second conflict is a dead letter.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Actors
#:package WolverineFx.Postgresql
#:package WolverineFx.RuntimeCompilation

using System.Collections.Concurrent;
using JasperFx;
using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Actors;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

await using var postgres = await Check.PostgresAsync();
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(PlainHandler)).IncludeType<Tally>();
    opts.PersistMessagesWithPostgresql(postgres.GetConnectionString(), "repro").EnableMessageTransport(x => x.AutoProvision());
    opts.UseActors(x => x.GlobalPartitioned(t => t.UseShardedPostgresqlQueues("tally", 4)));
    opts.Services.AddResourceSetupOnStartup();
    opts.OnException<ConcurrencyException>().RetryTimes(5);
}).StartAsync();

foreach (var failures in new[] { 1, 2 })
    foreach (object message in new object[] { new Plain(Guid.NewGuid(), failures), new Count(Guid.NewGuid(), failures) })
    {
        await host.MessageBus().SendAsync(message);

        // An actor waits until its slot has an owner, which takes up to half a minute. Then five seconds are enough for the retries
        await Check.UntilAsync(() => Attempts.Of(message) > 0, 60);
        await Check.UntilAsync(() => Attempts.Of(message) > failures, 5);
        var handled = Attempts.Of(message) > failures;
        var (what, saw) = ($"{(message is Count ? "an actor" : "an ordinary handler")} that loses {failures} time{(failures == 1 ? "" : "s")}", $"{Attempts.Of(message)} runs, {(handled ? "handled" : "not handled")}");
        if (message is Count && failures == 2) Check.Expect(what, handled, saw);
        else Check.Compare(what, handled, saw);
    }

return Check.Result();

public record Plain(Guid Id, int Failures);
public record Count(Guid TallyId, int Failures);

public static class Attempts
{
    private static readonly ConcurrentDictionary<object, int> Runs = new();
    public static int Of(object message) => Runs.GetValueOrDefault(message);
    public static void Next(object message, int failures)
    {
        if (Runs.AddOrUpdate(message, 1, (_, n) => n + 1) <= failures) throw new ConcurrencyException("another writer was first", null);
    }
}

public static class PlainHandler { public static void Handle(Plain message) => Attempts.Next(message, message.Failures); }

[Actor("tally")]
public class Tally : Actor
{
    public Guid Id { get; set; }
    public static Tally Start(Count message) { Attempts.Next(message, message.Failures); return new Tally { Id = message.TallyId }; }
}
