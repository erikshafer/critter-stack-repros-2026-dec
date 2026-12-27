// What Bobcat's ThenHandled says of a message that was invoked: it passes for a handler that threw, and ThenHandled<T>(service)
// fails for one that worked. No database.
#:property PublishAot=false
#:project ../shared
#:package Bobcat
#:package WolverineFx.Bobcat
#:package WolverineFx.RuntimeCompilation

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Bobcat;
using Wolverine.Tracking;

using var host = await Host.CreateDefaultBuilder()
    .UseEnvironment("Development")
    .ConfigureLogging(x => x.ClearProviders())
    .UseWolverine(opts =>
    {
        opts.ServiceName = "other";
        opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(CallHandler));
    })
    .StartAsync();

var spec = new Spec(host);
await spec.WhenPublished(new Works());
Check.Compare("ThenHandled<T>(service), for a message through a queue", Passes(() => spec.ThenHandled<Works>("other")), Says(() => spec.ThenHandled<Works>("other")));
await spec.WhenPublished(new Throws());
Check.Compare("ThenHandled<T>() fails for a handler that threw, through a queue", !Passes(() => spec.ThenHandled<Throws>()), Says(() => spec.ThenHandled<Throws>()));

// A gRPC service that Wolverine generates invokes its message in the same way
await spec.WhenTracked("a call that is refused, and whose caller catches it", async x =>
{
    try { await x.InvokeAsync(new Throws()); }
    catch (InvalidOperationException) { }
});
Check.Expect("ThenHandled<T>() fails for a handler that threw, when invoked", !Passes(() => spec.ThenHandled<Throws>()), Says(() => spec.ThenHandled<Throws>()));
await spec.WhenTracked("a call that works", x => x.InvokeAsync(new Works()));
Check.Compare("ThenHandled<T>() passes for one that worked, when invoked", Passes(() => spec.ThenHandled<Works>()), Says(() => spec.ThenHandled<Works>()));
Check.Expect("ThenHandled<T>(service) passes for it too", Passes(() => spec.ThenHandled<Works>("other")), Says(() => spec.ThenHandled<Works>("other")));
return Check.Result();

static string Says(Action step) => Passes(step) ? "it passes" : "it fails";

static bool Passes(Action step)
{
    try { step(); return true; }
    catch (SpecificationFailedException) { return false; }
}

public record Works;
public record Throws;

public class CallHandler
{
    public static void Handle(Works message) { }
    public static void Handle(Throws message) => throw new InvalidOperationException("no");
}

public class Spec(IHost host) : WolverineSpec(host);
