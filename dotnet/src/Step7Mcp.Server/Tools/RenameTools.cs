using System.ComponentModel;
using ModelContextProtocol.Server;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Server.Tools;

[McpServerToolType]
public sealed class RenameTools
{
    private readonly IStep7Bridge _bridge;
    private readonly ActiveProjectContext _context;

    public RenameTools(IStep7Bridge bridge, ActiveProjectContext context)
    {
        _bridge = bridge;
        _context = context;
    }

    [McpServerTool(Name = "step7_preview_tag_rename")]
    [Description("Dry-run preview of renaming/adding STEP 7 tags from PDF wiring diagram candidates (read-only).")]
    public object PreviewTagRename(
        [Description("Proposed tag mappings (Address, Symbol, optional DataType, Comment, DeviceTag, PageNumber).")] PdfIoCandidate[] candidates,
        [Description("Optional live STEP 7 project name or .s7p path.")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("Optional offline .sdf/.seq file for current Symbol Table.")] string sdf_file = "",
        [Description("Optional directory of exported .awl files for PLC cross-checking.")] string awl_directory = "",
        [Description("Prefix comments with '[P.<page>]' when PageNumber is provided.")] bool include_page_ref_in_comment = true,
        [Description("Automatically clean illegal chars and enforce 24-char max length.")] bool auto_sanitize = true,
        [Description("Automatically append _1/_2 suffix on symbol name collisions.")] bool auto_resolve_collisions = true,
        [Description("Keep existing symbols not in candidates.")] bool preserve_unmatched_existing = true)
    {
        var (resolvedProj, resolvedProg) = !string.IsNullOrWhiteSpace(sdf_file)
            ? ("", program)
            : _context.Resolve(project, program, required: false);

        var existingSymbols = _context.LoadExistingSymbols(resolvedProj, resolvedProg, sdf_file);
        IReadOnlyList<UsedAddressInfo> usedAddrs = Array.Empty<UsedAddressInfo>();
        if (!string.IsNullOrWhiteSpace(awl_directory))
        {
            var blocks = ActiveProjectContext.LoadBlocksFromDirectory(awl_directory);
            usedAddrs = AwlAnalyzer.BuildUsedAddressInventory(blocks, existingSymbols);
        }

        var (report, merged) = TagMapper.BuildRenamePlan(
            candidates,
            existingSymbols,
            usedAddrs,
            include_page_ref_in_comment,
            auto_sanitize,
            auto_resolve_collisions,
            preserve_unmatched_existing);

        return new
        {
            project = resolvedProj,
            report,
            markdown_summary = TagMapper.FormatDiffMarkdown(report),
            merged_symbol_count = merged.Count,
        };
    }

    [McpServerTool(Name = "step7_apply_tag_renames")]
    [Description("Apply validated tag renames into a STEP 7 Classic project (or write an importable .SDF file). Requires confirm_apply=true and zero unresolved conflicts.")]
    public object ApplyTagRenames(
        [Description("Proposed tag mappings.")] PdfIoCandidate[] candidates,
        [Description("Optional live STEP 7 project name or .s7p path.")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("Optional existing .sdf file (used as base when running offline).")] string sdf_file = "",
        [Description("Optional path to save the generated .SDF file.")] string output_sdf_path = "",
        [Description("'overwrite_operand' (recommended), 'overwrite_name', or 'insert'.")] string import_mode = "overwrite_operand",
        [Description("Prefix comments with '[P.<page>]'.")] bool include_page_ref_in_comment = true,
        [Description("Enforce STEP 7 Classic 24-char & character rules automatically.")] bool auto_sanitize = true,
        [Description("Resolve duplicate symbol names automatically.")] bool auto_resolve_collisions = true,
        [Description("Preserve untouched existing symbols.")] bool preserve_unmatched_existing = true,
        [Description("Optionally set BlockContainer AddressPriority to Symbolic (3) after import.")] bool switch_to_symbolic_priority = false,
        [Description("MUST be true to actually write to STEP 7 or disk.")] bool confirm_apply = false)
    {
        string resolvedProj;
        string resolvedProg;

        if (!string.IsNullOrWhiteSpace(project))
            (resolvedProj, resolvedProg) = _context.Resolve(project, program, required: true);
        else if (!string.IsNullOrWhiteSpace(output_sdf_path))
            (resolvedProj, resolvedProg) = ("", program);
        else
            (resolvedProj, resolvedProg) = _context.Resolve("", program, required: true);

        var existingSymbols = _context.LoadExistingSymbols(resolvedProj, resolvedProg, sdf_file);
        var (report, merged) = TagMapper.BuildRenamePlan(
            candidates,
            existingSymbols,
            Array.Empty<UsedAddressInfo>(),
            include_page_ref_in_comment,
            auto_sanitize,
            auto_resolve_collisions,
            preserve_unmatched_existing);

        var markdown = TagMapper.FormatDiffMarkdown(report);

        if (!confirm_apply)
        {
            return new
            {
                applied = false,
                project = resolvedProj,
                reason = "Safety guard: confirm_apply is false. Review markdown_summary and re-run with confirm_apply=true.",
                report,
                markdown_summary = markdown,
            };
        }

        if (report.ConflictCount > 0)
        {
            return new
            {
                applied = false,
                project = resolvedProj,
                reason = $"Aborted: {report.ConflictCount} unresolved conflict(s) found. Fix conflicts before applying.",
                report,
                markdown_summary = markdown,
            };
        }

        string? exportedSdf = null;
        if (!string.IsNullOrWhiteSpace(output_sdf_path))
        {
            exportedSdf = SdfParser.WriteSdfFile(output_sdf_path, merged, encoding: "auto", padAddress: true);
        }

        ImportSymbolTableResult? importResult = null;
        if (!string.IsNullOrWhiteSpace(resolvedProj))
        {
            var importPath = exportedSdf ?? SdfParser.WriteSdfFile(
                Path.Combine(Path.GetTempPath(), "step7_classic_mcp", $"import_{Guid.NewGuid():N}.sdf"),
                merged,
                encoding: "cp1252",
                padAddress: true);

            importResult = _bridge.ImportSymbolTable(
                resolvedProj,
                importPath,
                resolvedProg,
                importMode: import_mode,
                addressPriority: switch_to_symbolic_priority ? 3 : -1);
        }

        return new
        {
            applied = true,
            project = resolvedProj,
            merged_symbol_count = merged.Count,
            exported_sdf_path = exportedSdf,
            step7_import = importResult,
            report,
            markdown_summary = markdown,
        };
    }
}
