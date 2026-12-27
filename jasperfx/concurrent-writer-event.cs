// Bobcat can run a spec in which another writer saves an event while the act runs, with WhileActingOn. The Event Model's SpecificationBody
// has no property for that event, so the model can only say it in a note. No database.
#:property PublishAot=false
#:project ../shared
#:package JasperFx.Events

using JasperFx.Events.EventModeling;

// Those that JasperFx.Events 3.38.2 has. A new one is likely to be the one that is missing, so look at it
string[] known = ["Status", "Rule", "Note", "GivenEvents", "Context", "Clock", "Tenant", "Actor", "Act", "Outcomes", "Refuses", "IsEmpty"];
var names = typeof(SpecificationBody).GetProperties().Select(x => x.Name).ToArray();
Check.Compare("there is a property for the events before the act", names.Contains("GivenEvents"), string.Join(", ", names));
var more = names.Except(known).ToArray();
Check.Expect("there is one for an event that another writer saves during it", more.Length > 0, more.Length == 0 ? "none" : string.Join(", ", more));
return Check.Result();
