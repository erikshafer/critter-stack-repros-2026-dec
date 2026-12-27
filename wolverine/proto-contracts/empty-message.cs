// With UseProtobufSerialization(), a message whose fields all have their default value is not received: Protobuf writes it as zero
// bytes, and the receiving side takes that for a missing body. No database.
#:property PublishAot=false
#:project ../../shared
#:project Contracts
#:package WolverineFx
#:package WolverineFx.Protobuf
#:package WolverineFx.RuntimeCompilation

using Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Protobuf;
using Wolverine.Tracking;
using Wolverine.Transports.Tcp;

var port = Check.FreePort();
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(HelloHandler));
    opts.PublishMessage<Hello>().ToPort(port);
    opts.ListenAtPort(port);
    opts.UseProtobufSerialization();
}).StartAsync();

foreach (var name in new[] { "Ann", "" })
{
    var session = await host.TrackActivity().DoNotAssertOnExceptionsDetected().IncludeExternalTransports().SendMessageAndWaitAsync(new Hello { Name = name });
    var received = HelloHandler.Received.Contains(name);
    var saw = received ? "received" : $"not received, {session.AllExceptions().FirstOrDefault()?.Message ?? "and no error"}";
    if (name == "") Check.Expect("a message whose only field is empty", received, saw);
    else Check.Compare("a message with a name", received, saw);
}

return Check.Result();

public static class HelloHandler
{
    public static readonly List<string> Received = [];
    public static void Handle(Hello message) => Received.Add(message.Name);
}
