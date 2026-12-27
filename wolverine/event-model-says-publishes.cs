// The Event Model lists the event that an EventSourcedActor's handler returns as a published message too, and then asks how it should be
// delivered. The event is only appended to the actor's stream. The app is in event-model-app. No database.
#:property PublishAot=false
#:project ../shared

var app = await Check.BuildAsync("event-model-app");
var (_, output) = await Check.RunAsync("dotnet", Path.GetDirectoryName(app)!, app, "describe-event-model");

var saw = Slice("OpenGate");
Check.Compare("a handler for an ordinary aggregate", saw == "emits: GateOpened", saw);
saw = Slice("OpenDoor");
Check.Expect("a handler on an actor", saw == "emits: DoorOpened", saw);
return Check.Result();

// What the description of one command says that it emits and publishes
string Slice(string command) => string.Join(", ", output.Split('\n').SkipWhile(x => !x.TrimStart().StartsWith($"{command}  [Command]")).Skip(1)
    .TakeWhile(x => !x.Contains("  [")).Select(x => x.Trim()).Where(x => x.StartsWith("emits:") || x.StartsWith("publishes:")));
