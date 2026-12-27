// A proto-first service stub overrides one call itself. Wolverine generates its own over it, and says nothing.
// Either the override should run, or the start should refuse or warn. No database.
#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:project ../../shared
#:project Contracts
#:package WolverineFx
#:package WolverineFx.Grpc
#:package WolverineFx.RuntimeCompilation

using System.Net;
using Contracts;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Wolverine;
using Wolverine.Grpc;

var warnings = new Warnings();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.Logging.ClearProviders().AddProvider(warnings);
builder.WebHost.ConfigureKestrel(x => x.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
builder.Host.UseWolverine(opts => opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(GreetingHandlers)));
builder.Services.AddGrpc();
builder.Services.AddWolverineGrpc();
await using var app = builder.Build();
app.UseRouting();
app.MapWolverineGrpcServices();
string? refused = null;
try { await app.StartAsync(); }
catch (Exception e) { refused = e.Message.Split('\n')[0]; }

if (refused != null) Check.Expect("the stub's own override runs, or the start refuses or warns", true, refused);
else
{
    var told = warnings.Lines.Where(x => x.Contains("GreeterGrpcService")).ToArray();
    using var channel = GrpcChannel.ForAddress(app.Urls.Single());
    var client = new Greeter.GreeterClient(channel);
    var parted = (await client.PartAsync(new Goodbye())).Text;
    Check.Compare("a call that the stub does not override goes to the handler", parted == "the handler", $"answered by {parted}");
    var greeted = (await client.GreetAsync(new Hello())).Text;
    Check.Expect("the stub's own override runs, or the start refuses or warns", greeted == "the stub's override" || told.Length > 0, $"answered by {greeted}, warnings {told.Length}");
}

return Check.Result();

[WolverineGrpcService]
public abstract class GreeterGrpcService : Greeter.GreeterBase
{
    public override Task<Greeting> Greet(Hello request, ServerCallContext context) => Task.FromResult(new Greeting { Text = "the stub's override" });
}

public static class GreetingHandlers
{
    public static Greeting Handle(Hello request) => new() { Text = "the handler" };
    public static Greeting Handle(Goodbye request) => new() { Text = "the handler" };
}
