// When the commit fails and OnCommitFailed answers 409, the answer still has the Location of the thing that was not saved.
#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:project ../shared
#:package WolverineFx.Http
#:package WolverineFx.Marten
#:package WolverineFx.RuntimeCompilation

using JasperFx;
using JasperFx.Resources;
using Marten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

await using var postgres = await Check.PostgresAsync();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddMarten(m =>
{
    m.Connection(postgres.GetConnectionString());
    m.DatabaseSchemaName = "location_repro";
    m.Schema.For<Thing>().UniqueIndex(x => x.Number);
}).IntegrateWithWolverine();
builder.Host.UseWolverine(opts => opts.Policies.AutoApplyTransactions());
builder.Services.AddWolverineHttp();
builder.Services.AddResourceSetupOnStartup();

await using var app = builder.Build();
app.MapWolverineEndpoints();
await app.StartAsync();

using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
var saw = await PostTwiceAsync("/typed-results");
Check.Compare("TypedResults.Created", saw.First != "none" && saw.Second == "none", saw.Text);
saw = await PostTwiceAsync("/creation-response");
Check.Expect("CreationResponse", saw.Second == "none", saw.Text);
saw = await PostTwiceAsync("/accept-response");
Check.Expect("AcceptResponse", saw.Second == "none", saw.Text);
return Check.Result();

// The second one breaks the unique index, so it is answered 409 and nothing is saved
async Task<(string First, string Second, string Text)> PostTwiceAsync(string route)
{
    var answers = new List<HttpResponseMessage>();
    for (var i = 0; i < 2; i++) answers.Add(await http.PostAsJsonAsync(route, new Make(route.Length)));
    if (answers[1].StatusCode != System.Net.HttpStatusCode.Conflict) throw new InvalidOperationException($"{route} answered {(int)answers[1].StatusCode} the second time, not 409");
    var locations = answers.Select(x => x.Headers.Location?.ToString() ?? "none").ToArray();
    return (locations[0], locations[1], $"{(int)answers[0].StatusCode} with Location {locations[0]}, then {(int)answers[1].StatusCode} with Location {locations[1]}");
}

public record Make(int Number);
public class Thing { public Guid Id { get; set; } public int Number { get; set; } }

public static class CreationResponseEndpoint
{
    [WolverinePost("/creation-response")]
    public static (CreationResponse<Guid>, IMartenOp) Post(Make command)
    {
        var id = Guid.CreateVersion7();
        return (new CreationResponse<Guid>($"/things/{id}", id), MartenOps.Insert(new Thing { Id = id, Number = command.Number }));
    }

    public static ProblemDetails OnCommitFailed(DocumentAlreadyExistsException _) => new() { Status = 409, Detail = "In use" };
}

public static class TypedResultsEndpoint
{
    [WolverinePost("/typed-results")]
    public static (Created<Guid>, IMartenOp) Post(Make command)
    {
        var id = Guid.CreateVersion7();
        return (TypedResults.Created($"/things/{id}", id), MartenOps.Insert(new Thing { Id = id, Number = command.Number }));
    }

    public static ProblemDetails OnCommitFailed(DocumentAlreadyExistsException _) => new() { Status = 409, Detail = "In use" };
}

public static class AcceptResponseEndpoint
{
    [WolverinePost("/accept-response")]
    public static (AcceptResponse, IMartenOp) Post(Make command)
    {
        var id = Guid.CreateVersion7();
        return (new AcceptResponse($"/things/{id}"), MartenOps.Insert(new Thing { Id = id, Number = command.Number }));
    }

    public static ProblemDetails OnCommitFailed(DocumentAlreadyExistsException _) => new() { Status = 409, Detail = "In use" };
}
