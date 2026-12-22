using System.ComponentModel;
using ModelContextProtocol.Server;
using Step7Mcp.Core.Interfaces;

namespace Step7Mcp.Server.Tools;

[McpServerToolType]
public sealed class ConnectionTools
{
    private readonly IStep7Bridge _bridge;
    private readonly IOpenProjectDetector _detector;
    private readonly ActiveProjectContext _context;

    public ConnectionTools(IStep7Bridge bridge, IOpenProjectDetector detector, ActiveProjectContext context)
    {
        _bridge = bridge;
        _detector = detector;
        _context = context;
    }

    [McpServerTool(Name = "step7_health_check")]
    [Description("Check 32-bit COM connectivity to Siemens STEP 7 Classic (Simatic.Simatic.1).")]
    public object HealthCheck() => _bridge.Ping();

    [McpServerTool(Name = "step7_attach_open_project")]
    [Description("Automatically detect and attach to the project currently open in SIMATIC Manager.")]
    public object AttachOpenProject(
        [Description("Optional S7 program name inside the open project.")] string program = "")
    {
        var registered = _bridge.ListProjects();
        var scan = _detector.DetectOpenProjects(registered);

        if (!scan.SimaticManagerRunning)
        {
            return new
            {
                attached = false,
                simatic_manager_running = false,
                message = "SIMATIC Manager (S7tgtopx.exe) is not currently running. Open STEP 7 Classic and open your project, then try again.",
            };
        }

        if (scan.OpenProjects.Count == 0)
        {
            return new
            {
                attached = false,
                simatic_manager_running = true,
                window_titles = scan.WindowTitles,
                message = "SIMATIC Manager is running, but no open project window was detected. Open a project inside SIMATIC Manager and try again.",
            };
        }

        var primary = scan.OpenProjects[0];
        var projRef = primary.MatchedRegisteredName.Length > 0
            ? primary.MatchedRegisteredName
            : (primary.ProjectPath.Length > 0 ? primary.ProjectPath : primary.ProjectName);

        var progList = _bridge.ListPrograms(projRef);
        var selectedProgram = !string.IsNullOrWhiteSpace(program)
            ? program.Trim()
            : (progList.Programs.FirstOrDefault()?.Name ?? "");

        _context.SetActive(
            projRef,
            progList.ProjectName.Length > 0 ? progList.ProjectName : primary.ProjectName,
            progList.ProjectPath.Length > 0 ? progList.ProjectPath : primary.ProjectPath,
            selectedProgram);

        var blockCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int? symbolCount = null;
        if (progList.Programs.Count > 0)
        {
            try
            {
                var blocks = _bridge.ListBlocks(projRef, selectedProgram);
                foreach (var grp in blocks.GroupBy(b => b.BlockType))
                    blockCounts[grp.Key] = grp.Count();
            }
            catch { }

            try
            {
                var symRes = _bridge.ExportSymbolTable(projRef, selectedProgram);
                symbolCount = symRes.Symbols.Count;
            }
            catch { }
        }

        return new
        {
            attached = true,
            simatic_manager_running = true,
            project_name = _context.ProjectName,
            project_path = _context.ProjectPath,
            detected_window_title = primary.RawWindowTitle,
            selected_program = selectedProgram,
            programs = progList.Programs,
            block_counts = blockCounts,
            symbol_count = symbolCount,
            other_open_projects = scan.OpenProjects.Skip(1).Select(p => new
            {
                project_name = p.ProjectName,
                project_path = p.ProjectPath,
            }).ToList(),
        };
    }

    [McpServerTool(Name = "step7_list_projects")]
    [Description("List STEP 7 Classic projects currently registered in SIMATIC Manager.")]
    public object ListProjects() => _bridge.ListProjects();

    [McpServerTool(Name = "step7_list_programs")]
    [Description("List S7 programs inside a STEP 7 Classic project. Leave project empty to auto-detect the open SIMATIC Manager project.")]
    public object ListPrograms(
        [Description("Optional registered project name or .s7p path.")] string project = "")
    {
        var (projRef, _) = _context.Resolve(project);
        var res = _bridge.ListPrograms(projRef);
        return new
        {
            project_name = res.ProjectName,
            project_path = res.ProjectPath,
            programs = res.Programs,
        };
    }
}
