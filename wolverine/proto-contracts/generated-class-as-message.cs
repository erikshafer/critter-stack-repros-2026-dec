// A class generated from a .proto file, sent as a Wolverine message with the default JSON serializer, arrives without its lists and
// with the wrong side of a oneof, and there is no error. No database.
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

foreach (var protobuf in new[] { true, false })
{
    var port = Check.FreePort();
    using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
    {
        opts.Discovery.DisableConventionalDiscovery().IncludeType(typeof(ParcelHandler));
        opts.PublishMessage<Parcel>().ToPort(port);
        opts.ListenAtPort(port);
        if (protobuf) opts.UseProtobufSerialization();
    }).StartAsync();

    foreach (var parcel in new[] { new Parcel { Tags = { "a", "b" }, Rating = 5, Street = "Main" }, new Parcel { Rating = 1 } })
    {
        ParcelHandler.Received = null;
        var session = await host.TrackActivity().DoNotAssertOnExceptionsDetected().IncludeExternalTransports().SendMessageAndWaitAsync(parcel);
        var errors = session.AllExceptions().Count;
        var what = $"{(protobuf ? "UseProtobufSerialization()" : "the default serializer")}, {(parcel.Tags.Count == 0 ? "a parcel with a rating alone" : "a full parcel")}";
        var saw = $"sent {Says(parcel)}; received {(ParcelHandler.Received is { } got ? Says(got) : "nothing")}; errors {errors}";
        if (protobuf) Check.Compare(what, parcel.Equals(ParcelHandler.Received), saw);
        else Check.Expect($"{what}, arrives whole or fails", parcel.Equals(ParcelHandler.Received) || errors > 0, saw);
    }

    await host.StopAsync();
}

return Check.Result();

static string Says(Parcel x) =>
    $"tags [{string.Join(", ", x.Tags)}], rating {(x.HasRating ? x.Rating : "not set")}, place {x.PlaceCase}{(x.HasStreet ? $" '{x.Street}'" : x.HasStand ? $" {x.Stand}" : "")}";

public static class ParcelHandler
{
    public static Parcel? Received;
    public static void Handle(Parcel parcel) => Received = parcel;
}
