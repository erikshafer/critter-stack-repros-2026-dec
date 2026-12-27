// The app that three repros beside this folder ask for its event model. It never starts, so it needs no database
using JasperFx;
using JasperFx.Events.EventModeling;
using Marten;
using Wolverine;
using Wolverine.Actors;
using Wolverine.Http;
using Wolverine.Marten;
using Wolverine.Persistence.EventSourcing;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddMarten("Host=localhost;Database=postgres;Username=postgres;Password=postgres").IntegrateWithWolverine();
builder.Host.UseWolverine(opts =>
{
    opts.ServiceName = "Doors";
    opts.UseActors(_ => { });
});
builder.Services.AddWolverineHttp();

var app = builder.Build();
app.MapWolverineEndpoints();
return await app.RunJasperFxCommands(args);

public record OpenDoor(Guid DoorId);
public record DoorOpened(Guid DoorId);
public record CloseDoor(Guid DoorId);
public record DoorClosed(Guid DoorId);

public record OpenGate(Guid GateId);
public record GateOpened(Guid GateId);
public record CloseGate(Guid GateId);
public record GateClosed(Guid GateId);

[Actor("door")]
public class Door : EventSourcedActor
{
    public Guid Id { get; set; }
    public bool IsOpen { get; set; }

    public DoorOpened? Handle(OpenDoor command) => IsOpen ? null : new DoorOpened(Id);

    public void Apply(DoorOpened e) => IsOpen = true;
    public void Apply(DoorClosed e) => IsOpen = false;
}

// The same as an ordinary aggregate
public class Gate
{
    public Guid Id { get; set; }
    public bool IsOpen { get; set; }
    public void Apply(GateOpened e) => IsOpen = true;
    public void Apply(GateClosed e) => IsOpen = false;
}

[AggregateHandler]
public static class OpenGateHandler
{
    public static GateOpened? Handle(OpenGate command, Gate gate) => gate.IsOpen ? null : new GateOpened(gate.Id);
}

public class DoorModel : EventModelDefinition
{
    public override void Configure(EventModelBuilder model)
    {
        model.ForAggregate<Door>();
        model.ForAggregate<Gate>();

        // Built above
        model.Command<OpenDoor>().Emits<DoorOpened>().Against<Door>().OnStream<Door>();
        model.Command<OpenGate>().Emits<GateOpened>().Against<Gate>().OnStream<Gate>();

        // Not built yet, so scaffold writes something for them
        model.Command<CloseGate>().TriggeredBy(TriggerKind.Http).Emits<GateClosed>().Against<Gate>().OnStream<Gate>();
        model.Command<CloseDoor>().TriggeredBy(TriggerKind.Http).Emits<DoorClosed>().Against<Door>().OnStream<Door>();
    }
}
