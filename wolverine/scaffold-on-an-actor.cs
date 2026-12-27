// scaffold writes a [WriteModel] endpoint for a slice on an EventSourcedActor, as for an ordinary aggregate. That endpoint appends to
// the actor's stream past its mailbox, and no warning says so. The app is in event-model-app. No database.
#:property PublishAot=false
#:project ../shared

var app = await Check.BuildAsync("event-model-app");

// scaffold appends to the file that declares the command, so it gets a copy
var folder = Directory.CreateTempSubdirectory("repro-scaffold-").FullName;
File.Copy(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "event-model-app", "Program.cs"), Path.Combine(folder, "Program.cs"));
var (_, output) = await Check.RunAsync("dotnet", folder, app, "scaffold");
var code = string.Join('\n', Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
var posts = code.Split('\n').Where(x => x.Contains(" Post(Close")).Select(x => x.Trim()).ToArray();

var gate = posts.SingleOrDefault(x => x.Contains("CloseGate")) ?? "nothing";
Check.Compare("a slice on an ordinary aggregate gets an endpoint with its [WriteModel]", gate.Contains("[WriteModel] Gate"), gate);
var door = posts.SingleOrDefault(x => x.Contains("CloseDoor")) ?? "nothing";
var told = output.Split('\n').Any(x => x.Contains("WARN") && x.Contains("CloseDoor"));
Check.Expect("a slice on an actor does not, or there is a warning", !door.Contains("[WriteModel] Door") || told, $"{door}, {(told ? "with" : "without")} a warning");
return Check.Result();
