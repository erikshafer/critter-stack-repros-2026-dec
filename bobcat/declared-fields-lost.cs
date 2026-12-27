// import-event-model takes an event's fields from an example in an earlier slice, and not from the later slice that declares them.
// The identity is lost and the type is guessed. No database.
#:property PublishAot=false
#:project ../shared

foreach (var board in new[] { "shifts-declared-first", "shifts-given-first" })
{
    var import = await Import.RunAsync(board, "shifts");
    var stub = import.Line("public record ShiftEnded(");
    var id = import.After("model.Shape<ShiftEnded>()", 1);
    var right = stub.Contains("decimal Takings") && id.EndsWith(".Identity()");
    if (board == "shifts-declared-first") Check.Compare("the slice that declares ShiftEnded comes first", right, $"{stub} and {id}");
    else Check.Expect("an example of ShiftEnded comes before its declaration", right, $"{stub} and {id}");
}

return Check.Result();
