// A typed gRPC client made from a .proto file sends one correlation id with every call, and it is not the calling message's.
// A code-first client sends each message's own. No database.
#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:project ../../shared
#:project Contracts
#:package WolverineFx
#:package WolverineFx.Grpc
#:package WolverineFx.RuntimeCompilation

using System.Diagnostics;
using System.Net;
using System.ServiceModel;
using Contracts;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using ProtoBuf;
using ProtoBuf.Grpc.Server;
using Wolverine;
using Wolverine.Grpc;
using Wolverine.Grpc.Client;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(x => x.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
builder.Host.UseWolverine(opts => opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(ServerHandlers)));
builder.Services.AddGrpc();
builder.Services.AddCodeFirstGrpc();
builder.Services.AddWolverineGrpc();
await using var server = builder.Build();
server.UseRouting();
server.MapWolverineGrpcServices();
await server.StartAsync();

using var caller = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    var address = new Uri(server.Urls.Single());
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(CallerHandler));
    opts.Services.AddWolverineGrpcClient<Greeter.GreeterClient>(o => o.Address = address);
    opts.Services.AddWolverineGrpcClient<ICodeFirstGreeter>(o => o.Address = address);
}).StartAsync();

for (var i = 0; i < 3; i++)
{
    // Each message starts a trace of its own, and so has a correlation id of its own
    Activity.Current = null;
    await caller.MessageBus().InvokeAsync(new Act());
}

var calls = CallerHandler.Calls;
var distinct = calls.Select(x => x.Own).Distinct().Count();
Check.Compare("the messages have correlation ids of their own", distinct == 3, $"{distinct} for 3 messages");
var right = calls.Count(x => x.CodeFirst == x.Own);
Check.Compare("the code-first client sends the message's id", right == 3, $"right {right} of 3 times");
right = calls.Count(x => x.ProtoFirst == x.Own);
Check.Expect("the proto-first client sends the message's id", right == 3, $"right {right} of 3 times, and it sent {calls.Select(x => x.ProtoFirst).Distinct().Count()} different ids");
return Check.Result();

public record Act;

public static class CallerHandler
{
    public static readonly List<(string? Own, string ProtoFirst, string CodeFirst)> Calls = [];

    public static async Task Handle(Act act, IMessageContext context, Greeter.GreeterClient protoFirst, ICodeFirstGreeter codeFirst) =>
        Calls.Add((context.CorrelationId, (await protoFirst.GreetAsync(new Hello())).Text, (await codeFirst.Greet(new CodeFirstHello())).Text));
}

[ServiceContract, WolverineGrpcService]
public interface ICodeFirstGreeter
{
    Task<CodeFirstGreeting> Greet(CodeFirstHello request, ProtoBuf.Grpc.CallContext context = default);
}

[ProtoContract]
public class CodeFirstHello;

[ProtoContract]
public class CodeFirstGreeting
{
    [ProtoMember(1)] public string Text { get; set; } = "";
}

[WolverineGrpcService]
public abstract class GreeterGrpcService : Greeter.GreeterBase;

// Each answers with the correlation id that reached it
public static class ServerHandlers
{
    public static Greeting Handle(Hello request, IMessageContext context) => new() { Text = context.CorrelationId ?? "" };
    public static Greeting Handle(Goodbye request, IMessageContext context) => new() { Text = context.CorrelationId ?? "" };
    public static CodeFirstGreeting Handle(CodeFirstHello request, IMessageContext context) => new() { Text = context.CorrelationId ?? "" };
}
