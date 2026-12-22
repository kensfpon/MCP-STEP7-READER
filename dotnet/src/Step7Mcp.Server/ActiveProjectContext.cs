using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Server;

/// <summary>
/// Remembers the last attached/explicit STEP 7 project and program within this MCP server session.
/// </summary>
public sealed class ActiveProjectContext
{
    private readonly IStep7Bridge _bridge;
    private readonly IOpenProjectDetector _detector;
    private readonly object _lock = new();

    public string Project { get; private set; } = "";
    public string ProjectName { get; private set; } = "";
    public string ProjectPath { get; private set; } = "";
    public string Program { get; private set; } = "";

    public ActiveProjectContext(IStep7Bridge bridge, IOpenProjectDetector detector)
    {
        _bridge = bridge;
        _detector = detector;
    }

    public void SetActive(string projectRef, string projectName, string projectPath, string program)
    {
        lock (_lock)
        {
            Project = projectRef;
            ProjectName = projectName;
            ProjectPath = projectPath;
            Program = program;
        }
    }

    public (string Project, string Program) Resolve(string project = "", string program = "", bool required = true)
    {
        var projRef = (project ?? "").Trim();
        var progRef = (program ?? "").Trim();

        lock (_lock)
        {
            if (projRef.Length > 0)
            {
                if (!string.Equals(projRef, Project, StringComparison.OrdinalIgnoreCase))
                {
                    Project = projRef;
                    Program = progRef;
                }
                else if (progRef.Length > 0)
                {
                    Program = progRef;
                }
                return (Project, progRef.Length > 0 ? progRef : Program);
            }
        }

        var detected = TryDetectOpenProjectRef();
        lock (_lock)
        {
            if (detected.HasValue)
            {
                var (detRef, detName, detPath) = detected.Value;
                if (!string.Equals(detRef, Project, StringComparison.OrdinalIgnoreCase))
                    Program = "";

                Project = detRef;
                ProjectName = detName;
                ProjectPath = detPath;
                if (progRef.Length > 0)
                    Program = progRef;

                return (Project, progRef.Length > 0 ? progRef : Program);
            }

            if (Project.Length > 0)
                return (Project, progRef.Length > 0 ? progRef : Program);
        }

        if (required)
        {
            throw new InvalidOperationException(
                "No STEP 7 project specified and no open project was detected in SIMATIC Manager (S7tgtopx.exe). " +
                "Open your project in STEP 7 Classic first, or pass the project name / .s7p path.");
        }

        return ("", progRef);
    }

    public IReadOnlyList<SymbolEntry> LoadExistingSymbols(string project = "", string program = "", string sdfFile = "")
    {
        if (!string.IsNullOrWhiteSpace(sdfFile))
            return SdfParser.ReadSymbolFile(sdfFile);

        if (!string.IsNullOrWhiteSpace(project))
            return _bridge.ExportSymbolTable(project, program).Symbols;

        return Array.Empty<SymbolEntry>();
    }

    public static List<ParsedBlock> LoadBlocksFromDirectory(string awlDir)
    {
        var blocks = new List<ParsedBlock>();
        if (!Directory.Exists(awlDir))
            return blocks;

        var files = Directory.EnumerateFiles(awlDir, "*.awl")
            .Concat(Directory.EnumerateFiles(awlDir, "*.stl"))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
            blocks.AddRange(AwlAnalyzer.ParseAwlFile(file));

        return blocks;
    }

    private (string Ref, string Name, string Path)? TryDetectOpenProjectRef()
    {
        IReadOnlyList<ProjectInfo> registered;
        try
        {
            registered = _bridge.ListProjects();
        }
        catch
        {
            registered = Array.Empty<ProjectInfo>();
        }

        var scan = _detector.DetectOpenProjects(registered);
        if (scan.OpenProjects.Count == 0)
            return null;

        var primary = scan.OpenProjects[0];
        var projRef = primary.MatchedRegisteredName.Length > 0
            ? primary.MatchedRegisteredName
            : (primary.ProjectPath.Length > 0 ? primary.ProjectPath : primary.ProjectName);

        return (projRef, primary.ProjectName, primary.ProjectPath);
    }
}
