// "help scaffold" stops with an exception, since the description of one flag has square brackets, which the table of flags reads as
// markup. The app is in event-model-app. No database.
#:property PublishAot=false
#:project ../shared

var app = await Check.BuildAsync("event-model-app");
var help = await HelpAsync("codegen");
Check.Compare("help codegen", !help.Contains("Exception"), Says(help));
help = await HelpAsync("scaffold");
Check.Expect("help scaffold", !help.Contains("Exception"), Says(help));
return Check.Result();

async Task<string> HelpAsync(string command) => (await Check.RunAsync("dotnet", Path.GetDirectoryName(app)!, app, "help", command)).Output;

static string Says(string help) => help.Split('\n').FirstOrDefault(x => x.Contains("Exception"))?.Trim() ?? "the flags";
