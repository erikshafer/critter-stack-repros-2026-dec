// A model kept as one board file for each chapter: importing the second file warns that the first one's slices are gone from the board,
// and advises to delete them. No database.
#:property PublishAot=false
#:project ../shared

using System.Text.Json.Nodes;

// Both chapters in one file, imported one at a time
var both = Import.Read("chapter-shift");
both["slices"]!.AsArray().Add(Import.Read("chapter-ride")["slices"]![0]!.DeepClone());
var first = await Import.RunAsync(both, "both", "--chapter", "Shift");
var second = await Import.RunAsync(both, first, "--chapter", "Ride");
Check.Compare("one board file, imported a chapter at a time", !Removed(second), Says(second));

first = await Import.RunAsync("chapter-shift", "apart");
second = await Import.RunAsync("chapter-ride", first);
Check.Expect("a board file for each chapter", !Removed(second), Says(second));
return Check.Result();

static bool Removed(Import import) => import.Callouts.Any(x => x.Contains("[slice-removed-on-board]"));

static string Says(Import import) => import.Callouts.Length == 0 ? "no callout" : string.Join(" ", import.Callouts);
