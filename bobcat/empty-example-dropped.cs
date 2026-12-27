// import-event-model leaves out an example value that is empty, and says nothing. A spec about a missing address then reads like one
// that never names it. No database.
#:property PublishAot=false
#:project ../shared

var import = await Import.RunAsync("ride-two-specs", "ride", "--starts-stream", "RequestRide=Ride");
var acts = import.Lines("Act = SpecificationActDescriptor");
Check.Compare("the example \"1 Quay Street\" is in the act", acts[0].Contains("[\"address\"] = \"1 Quay Street\""), Values(acts[0]));
Check.Expect("the example \"\" is in the act, or there is a callout", acts[1].Contains("[\"address\"] = \"\"") || import.Callouts.Any(x => x.Contains("address")), Values(acts[1]));
return Check.Result();

static string Values(string act) => act[(act.IndexOf('{') + 2)..act.IndexOf('}')].Trim();
