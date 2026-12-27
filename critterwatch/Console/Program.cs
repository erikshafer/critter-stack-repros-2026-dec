using CritterWatch.Services.Hosting;
using Wolverine.Postgresql;

// The CritterWatch console: <connection> <port>. In Development it needs no licence key
if (args is not [var connection, var port]) throw new ArgumentException("Two arguments are needed");

var output = Console.Out;
Console.SetOut(TextWriter.Null); // Setting up the tables writes their SQL to the console

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Warning).AddConsole(x => x.LogToStandardErrorThreshold = LogLevel.Trace);
builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
builder.AddCritterWatch(connection, opts => opts.ListenToPostgresqlQueue("critterwatch"));

var app = builder.Build();
app.UseCritterWatch();
await app.StartAsync();
output.WriteLine("ready");

while (await Console.In.ReadLineAsync() is { } line && line != "stop")
{
}

await app.StopAsync();
