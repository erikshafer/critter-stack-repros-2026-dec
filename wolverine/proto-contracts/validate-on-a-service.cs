// A Validate method on a service class written by hand over a .proto file's base class is never called, and nothing says so.
// Either it should run, or the start should refuse or warn. No database.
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

if (refused != null) Check.Expect("Validate runs on a hand-written service, or the start refuses or warns", true, refused);
else
{
    var told = warnings.Lines.Where(x => x.Contains("GreeterGrpcService")).ToArray();
    using var channel = GrpcChannel.ForAddress(app.Urls.Single());
    var saw = await SaysAsync(() => new Greeter.GreeterClient(channel).GreetAsync(new Hello()).ResponseAsync);
    Check.Expect("Validate runs on a hand-written service, or the start refuses or warns", saw == "refused with InvalidArgument" || told.Length > 0, $"{saw}, warnings {told.Length}");
}

return Check.Result();

static async Task<string> SaysAsync(Func<Task<Greeting>> call)
{
    try { return $"answered by {(await call()).Text}"; }
    catch (RpcException e) { return $"refused with {e.StatusCode}"; }
}

// Mapped for its name. With [WolverineGrpcService] on it, Wolverine asks for an abstract class: that way is in validate-on-a-stub.cs
public class GreeterGrpcService : Greeter.GreeterBase
{
    public static Status? Validate(Hello request) => new Status(StatusCode.InvalidArgument, "always refused");

    public override Task<Greeting> Greet(Hello request, ServerCallContext context) => Task.FromResult(new Greeting { Text = "the service" });
}

public static class GreetingHandlers
{
    public static Greeting Handle(Hello request) => new() { Text = "the handler" };
}
