// A spec whose Then is empty says that the act records nothing. import-event-model writes it without any outcome, and says nothing, so
// what it expects is lost. No database.
#:property PublishAot=false
#:project ../shared

var import = await Import.RunAsync("shift-nothing-recorded", "shift");
var specs = import.Text.Split(".LinksToSpecification(")[1..];
Check.Compare("a spec that expects an event has its outcome", specs[0].Contains("Outcomes ="), Says(specs[0]));
Check.Expect("a spec that expects nothing says so, or there is a callout", specs[1].Contains("Outcomes =") || import.Callouts.Length > 0, Says(specs[1]));
return Check.Result();

static string Says(string spec) => $"{spec[..spec.IndexOf(',')]} {(spec.Contains("Outcomes =") ? "has outcomes" : "has an act and no outcomes")}";
