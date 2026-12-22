using System.ComponentModel;
using ModelContextProtocol.Server;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Server.Tools;

[McpServerToolType]
public sealed class SymbolTools
{
    private readonly IStep7Bridge _bridge;
    private readonly ActiveProjectContext _context;

    public SymbolTools(IStep7Bridge bridge, ActiveProjectContext context)
    {
        _bridge = bridge;
        _context = context;
    }

    [McpServerTool(Name = "step7_get_symbol_table")]
    [Description("Read the STEP 7 Classic Symbol Table (from open SIMATIC Manager project, named project, or .SDF/.SEQ file).")]
    public object GetSymbolTable(
        [Description("Optional project name or .s7p path (auto-detects open project if empty).")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("Optional path to an existing .sdf or .seq file (offline mode).")] string sdf_file = "",
        [Description("Optional area prefix filter (e.g. 'I', 'Q', 'M', 'FC', 'FB', 'DB', 'PIW').")] string filter_area = "",
        [Description("Optional substring filter matched against symbol, address, or comment.")] string search = "")
    {
        string resolvedProj = "";
        string sourceFile;
        IReadOnlyList<SymbolEntry> entries;

        if (!string.IsNullOrWhiteSpace(sdf_file))
        {
            sourceFile = sdf_file;
            entries = SdfParser.ReadSymbolFile(sdf_file);
        }
        else
        {
            (resolvedProj, var resolvedProg) = _context.Resolve(project, program);
            var exported = _bridge.ExportSymbolTable(resolvedProj, resolvedProg);
            sourceFile = exported.OutputPath;
            entries = exported.Symbols;
        }

        IEnumerable<SymbolEntry> filtered = entries;
        if (!string.IsNullOrWhiteSpace(filter_area))
        {
            var targetArea = filter_area.Trim().ToUpperInvariant();
            filtered = filtered.Where(e => string.Equals(SdfParser.GetAddressArea(e.Address), targetArea, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            filtered = filtered.Where(e =>
                e.Symbol.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Address.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Comment.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var list = filtered.ToList();
        return new
        {
            project = resolvedProj,
            source_file = sourceFile,
            total_symbols = entries.Count,
            returned_symbols = list.Count,
            symbols = list,
        };
    }
}
