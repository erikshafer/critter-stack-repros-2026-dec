// A client closes a server stream that it has opened, which is how a stream that stays open ends. The server logs a warning with
// the exception and its stack trace, the same as for a handler that fails. No database.
#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:project ../../shared
#:project Contracts
#:package WolverineFx
#:package WolverineFx.Grpc
#:package WolverineFx.RuntimeCompilation

using System.Net;
using System.Runtime.CompilerServices;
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
builder.Host.UseWolverine(opts => opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(WatchHandler)));
builder.Services.AddGrpc();
builder.Services.AddWolverineGrpc();
await using var app = builder.Build();
app.UseRouting();
app.MapWolverineGrpcServices();
await app.StartAsync();

using var channel = GrpcChannel.ForAddress(app.Urls.Single());
var client = new Lobby.LobbyClient(channel);

var saw = await LoggedAsync("ends");
Check.Compare("a stream that ends by itself", saw == "nothing logged", saw);
saw = await LoggedAsync("fails");
Check.Compare("a stream whose handler fails", saw != "nothing logged", saw);
saw = await LoggedAsync("stays open");
Check.Expect("a stream that its client closes", saw == "nothing logged", saw);
return Check.Result();

async Task<string> LoggedAsync(string kind)
{
    warnings.Lines.Clear();
    warnings.Exceptions.Clear();
    WatchHandler.Ended = new TaskCompletionSource();
    using (var call = client.Watch(new Hello { Name = kind }))
    {
        await call.ResponseStream.MoveNext(CancellationToken.None);
        try { if (kind != "stays open") await call.ResponseStream.MoveNext(CancellationToken.None); }
        catch (RpcException) { }
    }

    // What the server logs comes after the handler has ended
    await WatchHandler.Ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
    await Task.Delay(500);
    var trace = warnings.Exceptions.Sum(x => x.StackTrace?.Split('\n').Length ?? 0);
    return warnings.Lines.IsEmpty ? "nothing logged" : $"{string.Join(" | ", warnings.Lines)}, with {trace} lines of stack trace";
}

[WolverineGrpcService]
public abstract class LobbyGrpcService : Lobby.LobbyBase;

public static class WatchHandler
{
    public static TaskCompletionSource Ended = new();

    public static async IAsyncEnumerable<Greeting> Handle(Hello request, [EnumeratorCancellation] CancellationToken token)
    {
        try
        {
            yield return new Greeting { Text = "hello" };
            if (request.Name == "fails") throw new InvalidOperationException("the handler failed");
            if (request.Name == "stays open") await Task.Delay(Timeout.Infinite, token);
        }
        finally
        {
            Ended.TrySetResult();
        }
    }
}
