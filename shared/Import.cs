using System.Text.Json.Nodes;

/// <summary>One run of <c>critterstack import-event-model</c>, for the repros in bobcat/: what it said, and all the C# in its output folder.</summary>
public sealed record Import(string Folder, string Output, string Text)
{
    private static readonly string Here = (string)AppContext.GetData("EntryPointFileDirectoryPath")!;
    private static bool _restored;

    // Each begins with a warning sign and a space. A Windows console may turn the sign into another one
    public string[] Callouts => [.. Output.Split('\n').Where(x => x.Length > 2 && x[1] == ' ' && !char.IsLetterOrDigit(x[0]) && x[0] != ' ').Select(x => x[2..].TrimEnd())];

    public string[] Lines(string with) => [.. Text.Split('\n').Where(x => x.Contains(with)).Select(x => x.Trim())];

    public string Line(string with) => Lines(with).Single();

    public string After(string with, int lines)
    {
        var all = Text.Split('\n');
        return all[Array.FindIndex(all, x => x.Contains(with)) + lines].Trim();
    }

    public string Said(string with) => Output.Split('\n').Single(x => x.Contains(with)).Trim();

    /// <summary>A board from bobcat/boards</summary>
    public static JsonNode Read(string board) => JsonNode.Parse(File.ReadAllText(Path.Combine(Here, "boards", $"{board}.json")))!;

    public static Task<Import> RunAsync(string board, string name, params string[] args) => RunAsync(Read(board), name, args);
    public static Task<Import> RunAsync(string board, Import onto, params string[] args) => RunAsync(Read(board), onto, args);
    public static Task<Import> RunAsync(JsonNode board, string name, params string[] args) => RunAsync(board, Directory.CreateTempSubdirectory($"repro-{name}-"), args);

    /// <summary>Onto what an earlier import wrote</summary>
    public static Task<Import> RunAsync(JsonNode board, Import onto, params string[] args) => RunAsync(board, new DirectoryInfo(onto.Folder), args);

    private static async Task<Import> RunAsync(JsonNode board, DirectoryInfo folder, string[] args)
    {
        // The tool and its version are in dotnet-tools.json, at the root
        if (!_restored)
        {
            var (code, said) = await Check.RunAsync("dotnet", Here, "tool", "restore");
            if (code != 0) throw new InvalidOperationException(said);
            _restored = true;
        }

        var file = Path.Combine(folder.FullName, "board.json");
        await File.WriteAllTextAsync(file, board.ToJsonString());
        var (exitCode, output) = await Check.RunAsync("dotnet", Here,
            ["critterstack", "import-event-model", file, "--model", "Repro", "--namespace", "Repro", "--out", folder.FullName, .. args]);
        if (exitCode != 0) throw new InvalidOperationException(output);
        return new Import(folder.FullName, output, string.Join('\n', folder.EnumerateFiles("*.cs", SearchOption.AllDirectories).OrderBy(x => x.FullName).Select(x => File.ReadAllText(x.FullName))));
    }
}
