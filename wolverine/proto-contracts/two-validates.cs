// Two Validate methods in one proto-first stub, one for each request type, as Wolverine's gRPC handlers page describes. The host does
// not start, since each is written into every call and the generated class does not compile. The same cause as one-validate.cs. No database.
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
string? refused = null;
try
{
    app.MapWolverineGrpcServices();
    await app.StartAsync();
}
catch (Exception e) { refused = e.ToString().Split('\n').FirstOrDefault(x => x.StartsWith("CS"))?.Trim() ?? $"{e.GetType().Name}: {e.Message.Split('\n')[0]}"; }

Check.Expect("a stub with two Validates starts", refused == null, refused ?? "started");
if (refused == null)
{
    using var channel = GrpcChannel.ForAddress(app.Urls.Single());
    var client = new Greeter.GreeterClient(channel);
    foreach (var (name, wanted) in new[] { ("", "refused with InvalidArgument"), ("Ann", "answered by the handler") })
    {
        var saw = await SaysAsync(() => client.GreetAsync(new Hello { Name = name }).ResponseAsync);
        Check.Expect($"Hello from '{name}'", saw == wanted, saw);
        saw = await SaysAsync(() => client.PartAsync(new Goodbye { Name = name }).ResponseAsync);
        Check.Expect($"Goodbye from '{name}'", saw == wanted, saw);
    }
}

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
    public static Status? Validate(Goodbye request) => request.Name == "" ? new Status(StatusCode.InvalidArgument, "no name") : null;
}

public static class GreetingHandlers
{
    public static Greeting Handle(Hello request) => new() { Text = "the handler" };
    public static Greeting Handle(Goodbye request) => new() { Text = "the handler" };
}
