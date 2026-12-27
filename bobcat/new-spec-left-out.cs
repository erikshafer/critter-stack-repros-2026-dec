// A second import of a board leaves out a new spec of a slice that was imported before, and says nothing. The count that it prints
// includes that spec. No database.
#:property PublishAot=false
#:project ../shared

var first = await Import.RunAsync("ride-two-specs", "ride", "--starts-stream", "RequestRide=Ride");
var links = first.Lines(".LinksToSpecification(").Length;
Check.Compare("the first import, of 2 specs, has them", links == 2, $"{links} in the file");
var second = await Import.RunAsync("ride-three-specs", first, "--starts-stream", "RequestRide=Ride");
links = second.Lines(".LinksToSpecification(").Length;
Check.Expect("the second import adds the third, or there is a callout", links == 3 || second.Callouts.Any(x => x.Contains("second ride")), $"{links} in the file, and it says \"{second.Said("bound specification")}\"");
return Check.Result();
