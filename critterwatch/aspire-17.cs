// AddCritterWatch<TProject> can't be used from an Aspire 17 AppHost, which has no Projects types, and there is no overload that takes a
// path. AsCritterWatch() on a project added by its path does work. It only compiles the AppHost. No database.
#:property PublishAot=false
#:project ../shared

var folder = Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "aspire-17", "AppHost");
var (built, saw) = await BuildAsync("AsCritterWatch");
Check.Compare("AddDotnetProject(name, path).AsCritterWatch()", built, saw);
var (generic, error) = await BuildAsync("GENERIC");
var (path, other) = await BuildAsync("PATH");
Check.Expect("AddCritterWatch<TProject>(name), or an overload that takes a path", generic || path, generic || path ? "compiles" : $"{error}; and {other}");
return Check.Result();

async Task<(bool Built, string Saw)> BuildAsync(string way)
{
    var (code, output) = await Check.RunAsync("dotnet", folder, "build", $"-p:Way={way}");
    var error = output.Split('\n').FirstOrDefault(x => x.Contains("error "));
    return (code == 0, error == null ? "compiles" : error[error.IndexOf("error ")..].Split(" (are you")[0].Split(" [")[0]);
}
