// Runs the repros, three at a time, and says for each whether its fault is there.
//
//   dotnet run run.cs                                       all of them
//   dotnet run run.cs -- reminders proto-contracts          those whose path has one of these in it
//   dotnet run run.cs -- --wolverine 7.5.0                  on another version. Also --marten, --jasperfx, --bobcat, --critterwatch, --aspire
//   dotnet run run.cs -- --verbose                          with what each one says
//
// A version can also come from a package in local-packages/. It ends with 0 when every repro gave an answer, whether FAULT or fixed.
#:property PublishAot=false

using System.Diagnostics;
using System.Runtime.CompilerServices;

string[] libraries = ["Wolverine", "Marten", "JasperFx", "Bobcat", "CritterWatch", "Aspire"];
var root = Root();
var names = new List<string>();
var versions = new Dictionary<string, string>();
var verbose = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--verbose") verbose = true;
    else if (!args[i].StartsWith("--")) names.Add(args[i]);
    else if (libraries.FirstOrDefault(x => args[i].Equals($"--{x}", StringComparison.OrdinalIgnoreCase)) is { } library && i + 1 < args.Length)
        versions[$"{library}Version"] = args[++i]; // A property in Directory.Packages.props, which MSBuild also reads from the environment
    else
    {
        Console.Error.WriteLine($"What is {args[i]}? See the top of run.cs");
        return 2;
    }
}

string[] folders = ["wolverine", "wolverine/proto-contracts", "marten", "jasperfx", "bobcat", "critterwatch"];
var repros = folders.SelectMany(x => Directory.GetFiles(Path.Combine(root, x), "*.cs").Order())
    .Select(x => Path.GetRelativePath(root, x).Replace('\\', '/')[..^3])
    .Where(x => names.Count == 0 || names.Any(x.Contains)).ToArray();
if (repros.Length == 0)
{
    Console.Error.WriteLine("No repro has such a name");
    return 2;
}

// What several repros share is built first, so that no two of them build it at once
string[] projects = ["shared", "wolverine/proto-contracts/Contracts", "wolverine/event-model-app", "critterwatch/Service", "critterwatch/Console"];
foreach (var project in projects.Where(x => x == "shared" || repros.Any(r => r.StartsWith(x.Split('/')[0]))))
{
    var (code, output) = await DotnetAsync("build", project);
    if (code == 0) continue;
    Console.Error.WriteLine($"{project} does not build:{Environment.NewLine}{output}");
    return 2;
}

var results = new Dictionary<string, int>();
var clock = Stopwatch.StartNew();
await Parallel.ForEachAsync(repros, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (repro, _) =>
{
    var began = clock.Elapsed;
    // Without --no-cache, a program that was built before keeps the versions that it had
    var (code, output) = await DotnetAsync("run", "--no-cache", "--file", $"{repro}.cs");
    var lines = output.Split('\n').Select(x => x.TrimEnd()).Where(x => x != "").ToArray();
    var answered = code is 0 or 1 && lines.Any(x => x.StartsWith(code == 0 ? "fixed" : "FAULT"));
    lock (results)
    {
        results[repro] = answered ? code : 2;
        Console.WriteLine($"{(answered ? code == 0 ? "fixed" : "FAULT" : "ERROR")}   {repro}, {(clock.Elapsed - began).TotalSeconds:0} s");
        if (verbose || !answered)
            foreach (var line in lines) Console.WriteLine($"        {line}");
    }
});

Console.WriteLine();
Console.WriteLine($"{results.Count(x => x.Value == 1)} with the fault, {results.Count(x => x.Value == 0)} fixed, {results.Count(x => x.Value == 2)} without an answer, in {clock.Elapsed.TotalSeconds:0} s");
return results.ContainsValue(2) ? 2 : 0;

async Task<(int Code, string Output)> DotnetAsync(params string[] arguments)
{
    var info = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var (name, version) in versions) info.Environment[name] = version;
    using var process = Process.Start(info)!;
    var texts = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
    await process.WaitForExitAsync();
    return (process.ExitCode, string.Concat(texts));
}

static string Root([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
