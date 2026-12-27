// One Validate method in a proto-first stub, which should run for its own request type only. It also runs in front of the stub's other
// calls, on a blank request that Wolverine makes for it, and so refuses them. No database.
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
await app.StartAsync();

using var channel = GrpcChannel.ForAddress(app.Urls.Single());
var client = new Greeter.GreeterClient(channel);
var saw = await SaysAsync(() => client.GreetAsync(new Hello()).ResponseAsync);
Check.Compare("the request that Validate takes", saw == "refused with InvalidArgument", saw);
saw = await SaysAsync(() => client.PartAsync(new Goodbye()).ResponseAsync);
Check.Expect("the stub's other request, which has no Validate", saw == "answered by the handler", saw);
return Check.Result();

static async Task<string> SaysAsync(Func<Task<Greeting>> call)
{
    try { return $"answered by {(await call()).Text}"; }
    catch (RpcException e) { return $"refused with {e.StatusCode}"; }
}

[WolverineGrpcService]
public abstract class GreeterGrpcService : Greeter.GreeterBase
{
    public static Status? Validate(Hello request) => request.Name == "" ? new Status(StatusCode.InvalidArgument, "no name") : null;
}

public static class GreetingHandlers
{
    public static Greeting Handle(Hello request) => new() { Text = "the handler" };
    public static Greeting Handle(Goodbye request) => new() { Text = "the handler" };
}
