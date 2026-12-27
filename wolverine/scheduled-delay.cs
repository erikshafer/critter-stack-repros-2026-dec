// Bobcat's ThenMessageScheduled<T>(delay) passes for a delay that is not the one it names. No database.
#:property PublishAot=false
#:project ../shared
#:package Bobcat
#:package WolverineFx.Bobcat
#:package WolverineFx.RuntimeCompilation

using Bobcat;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Bobcat;

using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(Handlers))).StartAsync();

var spec = new Spec(host);
await spec.WhenPublished(new Start(3600));
Check.Compare("due in an hour, and the step says an hour", Passes(TimeSpan.FromHours(1)), Says(TimeSpan.FromHours(1)));
Check.Expect("due in an hour, and the step says two hours", !Passes(TimeSpan.FromHours(2)), Says(TimeSpan.FromHours(2)));
Check.Expect("due in an hour, and the step says 36 seconds", !Passes(TimeSpan.FromSeconds(36)), Says(TimeSpan.FromSeconds(36)));
return Check.Result();

string Says(TimeSpan delay) => Passes(delay) ? "it passes" : "it fails";

bool Passes(TimeSpan delay)
{
    try { spec.ThenMessageScheduled<Ring>(delay); return true; }
    catch (SpecificationFailedException) { return false; }
}

public record Start(int Seconds);
public record Ring;

public static class Handlers
{
    public static OutgoingMessages Handle(Start message)
    {
        var outgoing = new OutgoingMessages();
        outgoing.Delay(new Ring(), TimeSpan.FromSeconds(message.Seconds));
        return outgoing;
    }

    public static void Handle(Ring message) { }
}

public class Spec(IHost host) : WolverineSpec(host);
