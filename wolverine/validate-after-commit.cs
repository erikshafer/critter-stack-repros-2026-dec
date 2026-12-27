// On an event-sourced saga or actor, an instance Validate runs after the handler and after its events are saved, so Stop stops nothing.
// On a message that starts one, it is called on null.
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Marten
#:package WolverineFx.RuntimeCompilation

using JasperFx.Resources;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Marten;

await using var postgres = await Check.PostgresAsync();
using var host = await Host.CreateDefaultBuilder().UseEnvironment("Development").ConfigureLogging(x => x.ClearProviders()).UseWolverine(opts =>
{
    opts.Durability.Mode = DurabilityMode.Solo;
    opts.Discovery.DisableConventionalDiscovery().IncludeType<Order>().IncludeType<Parcel>().IncludeType<Basket>();
    opts.Services.AddMarten(m =>
    {
        m.Connection(postgres.GetConnectionString());
        m.DatabaseSchemaName = "validate_repro";
    }).IntegrateWithWolverine();
    opts.Services.AddResourceSetupOnStartup();
}).StartAsync();

var id = Guid.NewGuid();
await SeedAsync<Parcel>(id);
var (caller, events) = await InvokeAsync(new ShipParcel(id), id);
Check.Compare("a static Validate that says Stop", events == "Started", $"events {events}, the caller saw {caller}");

id = Guid.NewGuid();
await using (var session = Store().LightweightSession())
{
    session.Store(new Basket { Id = id });
    await session.SaveChangesAsync();
}

await host.MessageBus().InvokeAsync(new ShipBasket(id));
await using (var session = Store().QuerySession())
{
    var shipped = (await session.LoadAsync<Basket>(id))!.Shipped;
    Check.Compare("an instance Validate that says Stop, on a document saga", !shipped, shipped ? "the handler ran" : "the handler did not run");
}

id = Guid.NewGuid();
await SeedAsync<Order>(id);
(caller, events) = await InvokeAsync(new ShipOrder(id), id);
Check.Expect("an instance Validate that says Stop, on an event-sourced saga", events == "Started", $"events {events}, the caller saw {caller}");

id = Guid.NewGuid();
(caller, events) = await InvokeAsync(new PlaceOrder(id), id);
Check.Expect("a message that starts that saga", caller == "no exception", $"events {events}, the caller saw {caller}");
return Check.Result();

IDocumentStore Store() => host.Services.GetRequiredService<IDocumentStore>();

async Task SeedAsync<T>(Guid stream) where T : class
{
    await using var session = Store().LightweightSession();
    session.Events.StartStream<T>(stream, new Started(stream));
    await session.SaveChangesAsync();
}

async Task<(string Caller, string Events)> InvokeAsync(object message, Guid stream)
{
    var caller = "no exception";
    try { await host.MessageBus().InvokeAsync(message); }
    catch (Exception e) { caller = e.GetType().Name; }
    await using var session = Store().QuerySession();
    return (caller, string.Join(" and ", (await session.Events.FetchStreamAsync(stream)).Select(x => x.Data.GetType().Name)));
}

public record PlaceOrder(Guid OrderId);
public record ShipOrder(Guid OrderId);
public record ShipBasket(Guid BasketId);
public record ShipParcel(Guid ParcelId);
public record Started(Guid Id);
public record Shipped;

public class Order : EventSourcedSaga
{
    public Guid Id { get; set; }
    public static Started Start(PlaceOrder command) => new(command.OrderId);

    // Meant to refuse a second or an early shipping, by looking at the saga's own state
    public HandlerContinuation Validate(Envelope envelope) =>
        envelope.Message is ShipOrder ? HandlerContinuation.Stop : HandlerContinuation.Continue;

    public Shipped Handle(ShipOrder command) => new();
    public void Apply(Started e) => Id = e.Id;
    public void Apply(Shipped e) { }
}

public class Parcel : EventSourcedSaga
{
    public Guid Id { get; set; }

    public static HandlerContinuation Validate(Envelope envelope) =>
        envelope.Message is ShipParcel ? HandlerContinuation.Stop : HandlerContinuation.Continue;

    public Shipped Handle(ShipParcel command) => new();
    public void Apply(Started e) => Id = e.Id;
    public void Apply(Shipped e) { }
}

public class Basket : Saga
{
    public Guid Id { get; set; }
    public bool Shipped { get; set; }
    public HandlerContinuation Validate() => HandlerContinuation.Stop;
    public void Handle(ShipBasket command) => Shipped = true;
}
