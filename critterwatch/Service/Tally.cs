using Wolverine;
using Wolverine.Actors;

// In a namespace, as an application's messages are: the history of an actor doesn't show its fault without one
namespace Tallies;

public record NodeName(string Name);

public record StartTally(Guid TallyId);
public record Add(Guid TallyId, int No);
public record TallyStarted(Guid TallyId, string Node);
public record Added(int No, string Node);

[Actor("tally")]
public class Tally : EventSourcedActor
{
    public Guid Id { get; set; }

    public static TallyStarted Start(StartTally command, NodeName node) => new(command.TallyId, node.Name);
    public Added Handle(Add command, NodeName node) => new(command.No, node.Name);
    public void Apply(TallyStarted e) => Id = e.TallyId;
    public void Apply(Added e) { }
}
