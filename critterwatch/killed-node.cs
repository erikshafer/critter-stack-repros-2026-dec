// CritterWatch's Cluster tab goes on starting over the "Last health check" of a node that was killed, so for most of a minute the dead
// node looks as fresh as the living one. It reads the page in a browser: Chrome, or the program that CHROME names. It takes two minutes.
#:property PublishAot=false
#:project ../shared
#:package Microsoft.Playwright

using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

var service = await Check.BuildAsync("Service");
var console = await Check.BuildAsync("Console");
await using var postgres = await Check.PostgresAsync();
var (connection, port) = (postgres.GetConnectionString(), Check.FreePort());
await using var one = await Child.StartAsync(service, "one", connection, "own");
await using var two = await Child.StartAsync(service, "two", connection, "own");
await using var watching = await Child.StartAsync(console, connection, $"{port}");

using var playwright = await Playwright.CreateAsync();
var chrome = Environment.GetEnvironmentVariable("CHROME");
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    Channel = chrome == null ? "chrome" : null, ExecutablePath = chrome, Args = OperatingSystem.IsLinux() ? ["--no-proxy-server", "--no-sandbox"] : ["--no-proxy-server"]
});
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 900 } });
await page.GotoAsync($"http://127.0.0.1:{port}/service/tallies?tab=cluster");
if (!await Check.UntilAsync(async () => await AgeAsync(one) != null && await AgeAsync(two) != null, 90)) throw new TimeoutException("The page never showed a health check of both nodes");

one.Kill();
var clock = Stopwatch.StartNew();
var (living, dead, at, shown) = (0, true, 0, 0);
while (clock.Elapsed < TimeSpan.FromSeconds(50))
{
    await Task.Delay(1000);
    living = Math.Max(living, await AgeAsync(two) ?? 0);

    // The dead node can't have been checked since the kill
    var since = (int)clock.Elapsed.TotalSeconds;
    if (await AgeAsync(one) is not { } age || age >= since - 5) continue;
    dead = false;
    if (since - age > at - shown) (at, shown) = (since, age);
}

Check.Compare("the living node's last health check is never more than 40 s ago", living <= 40, $"at most {living} s ago");
Check.Expect("the killed node's last health check is not after the kill", dead, dead ? "never after it" : $"{at} s after the kill, the page says {shown} s ago");
return Check.Result();

// How many seconds ago a node was last checked, as the page says
async Task<int?> AgeAsync(Child node)
{
    var text = await page.InnerTextAsync("body");
    var found = Regex.Match(text, $@"\bNode {node.Ready}\b.*?Last health check\s+(?:(\d+)([smh]) ago|just now)", RegexOptions.Singleline);
    if (!found.Success) return null;
    return found.Groups[1].Success ? int.Parse(found.Groups[1].Value) * (found.Groups[2].Value switch { "s" => 1, "m" => 60, _ => 3600 }) : 0;
}
