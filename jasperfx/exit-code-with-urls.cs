// A host that fails to start ends with exit code 0 when --urls is among its arguments, so a container platform takes it for one that
// ended well. No database.
#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:project ../shared
#:package JasperFx

using JasperFx;

// This program runs itself, as the service that can't start
if (Environment.GetEnvironmentVariable("REPRO_SERVICE") != null)
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.ApplyJasperFxExtensions();
    builder.Services.AddHostedService<FailsToStart>();
    return await builder.Build().RunJasperFxCommands(args);
}

Environment.SetEnvironmentVariable("REPRO_SERVICE", "yes");
foreach (var with in new[] { "", "--environment Development", $"--urls http://127.0.0.1:{Check.FreePort()}" })
{
    var (code, output) = await Check.RunAsync(Environment.ProcessPath!, Environment.CurrentDirectory, with.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    if (!output.Contains("can't start")) throw new InvalidOperationException(output);
    var what = $"a service that can't start, with {(with == "" ? "no arguments" : with.Split(' ')[0])}";
    if (with.StartsWith("--urls")) Check.Expect(what, code != 0, $"exit code {code}");
    else Check.Compare(what, code != 0, $"exit code {code}");
}

return Check.Result();

public class FailsToStart : IHostedService
{
    public Task StartAsync(CancellationToken token) => throw new InvalidOperationException("can't start");
    public Task StopAsync(CancellationToken token) => Task.CompletedTask;
}
