// Bobcat's ThenMatches names its step after Bobcat's own type, "the ExpectedItems matches". Only the wording is off. No database.
#:property PublishAot=false
#:project ../shared
#:package Bobcat
#:package WolverineFx.Bobcat

using Bobcat;
using Bobcat.Engine;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Bobcat;

using var host = Host.CreateDefaultBuilder().ConfigureLogging(x => x.ClearProviders()).UseWolverine().Build();
var spec = new Spec(host);
string[] names = ["a", "b"];

var text = StepText(() => spec.ThenMatches(names, new[] { "a", "b" }));
Check.Compare("ThenMatches with a bare collection", text.Contains("collection"), $"\"{text}\"");
text = StepText(() => spec.ThenMatches(names, Expect.Exactly("a", "b")));
Check.Expect("with Expect.Exactly", !text.Contains("ExpectedItems"), $"\"{text}\"");
text = StepText(() => spec.ThenMatches(names, Expect.InAnyOrder("b", "a")));
Check.Expect("with Expect.InAnyOrder", !text.Contains("ExpectedItems"), $"\"{text}\"");
text = StepText(() => spec.ThenMatches(Array.Empty<string>(), Expect.NoItems()));
Check.Expect("with Expect.NoItems", !text.Contains("ExpectedItems"), $"\"{text}\"");
return Check.Result();

static string StepText(Action step)
{
    using var recording = ScenarioRecorder.Begin("Step text", "one step", null, Guid.NewGuid());
    step();
    return recording.Steps.Single().Text;
}

public class Spec(IHost host) : WolverineSpec(host);
