using System.ComponentModel;
using ModelContextProtocol.Server;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Server.Tools;

[McpServerToolType]
public sealed class BlockTools
{
    private readonly IStep7Bridge _bridge;
    private readonly ActiveProjectContext _context;

    public BlockTools(IStep7Bridge bridge, ActiveProjectContext context)
    {
        _bridge = bridge;
        _context = context;
    }

    [McpServerTool(Name = "step7_list_blocks")]
    [Description("List PLC blocks (OB, FB, FC, DB, UDT, SFB, SFC, VAT) in a STEP 7 Classic program.")]
    public object ListBlocks(
        [Description("Optional project name or .s7p path (auto-detects open project if empty).")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("Optional filter list, e.g. ['OB', 'FB', 'FC', 'DB'].")] string[]? block_types = null)
    {
        var (projRef, progRef) = _context.Resolve(project, program);
        var allBlocks = _bridge.ListBlocks(projRef, progRef);

        IReadOnlyList<BlockInfo> filtered = allBlocks;
        if (block_types is { Length: > 0 })
        {
            var filter = block_types.Select(t => t.Trim().ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            filtered = allBlocks.Where(b => filter.Contains(b.BlockType)).ToList();
        }

        return new
        {
            project = projRef,
            program = progRef,
            block_count = filtered.Count,
            blocks = filtered,
        };
    }

    [McpServerTool(Name = "step7_read_block")]
    [Description("Export and parse a specific STEP 7 Classic block (OB, FB, FC, DB, UDT).")]
    public object ReadBlock(
        [Description("Block identifier (e.g. 'FB1', 'FC 10', 'DB20', 'OB1') or symbolic name.")] string block_name,
        [Description("Optional project name or .s7p path (auto-detects open project if empty).")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("If true, export with absolute operands (I 0.0) instead of symbolic names.")] bool absolute_addresses = false,
        [Description("Include the full exported .AWL source code in the response.")] bool include_raw_source = true)
    {
        var (projRef, progRef) = _context.Resolve(project, program);
        var tempFile = Path.Combine(
            Path.GetTempPath(),
            "step7_classic_mcp",
            "blocks",
            $"{Guid.NewGuid():N}.awl");

        var awlPath = _bridge.ExportBlockSource(projRef, block_name, tempFile, progRef, absolute_addresses);
        var parsed = AwlAnalyzer.ParseAwlFile(awlPath);

        if (parsed.Count == 0)
        {
            return new
            {
                project = projRef,
                exported_file = awlPath,
                warning = "Block exported but no AWL block body could be parsed (check Know-How Protection).",
                raw_source = include_raw_source && File.Exists(awlPath) ? SdfParser.ReadTextWithFallback(awlPath) : "",
            };
        }

        var block = parsed[0];
        return new
        {
            project = projRef,
            exported_file = awlPath,
            block_type = block.BlockType,
            block_number = block.BlockNumber,
            raw_identifier = block.RawIdentifier,
            title = block.Title,
            version = block.Version,
            author = block.Author,
            family = block.Family,
            name_header = block.NameHeader,
            comment = block.Comment,
            is_instance_db = block.IsInstanceDb,
            instance_of = block.InstanceOf,
            inputs = block.Inputs,
            outputs = block.Outputs,
            in_outs = block.InOuts,
            statics = block.Statics,
            temps = block.Temps,
            db_fields = block.DbFields,
            called_blocks = block.CalledBlocks,
            used_addresses = block.UsedAddresses,
            network_count = block.NetworkCount,
            raw_source = include_raw_source ? block.RawSource : null,
        };
    }

    [McpServerTool(Name = "step7_get_program_structure")]
    [Description("Export and read the STEP 7 call hierarchy / program structure.")]
    public object GetProgramStructure(
        [Description("Optional project name or .s7p path (auto-detects open project if empty).")] string project = "",
        [Description("Optional S7 program name.")] string program = "")
    {
        var (projRef, progRef) = _context.Resolve(project, program);
        var outFile = Path.Combine(
            Path.GetTempPath(),
            "step7_classic_mcp",
            $"program_structure_{Guid.NewGuid():N}.txt");

        var saved = _bridge.ExportProgramStructure(projRef, outFile, progRef);
        var text = File.Exists(saved) ? SdfParser.ReadTextWithFallback(saved) : "";

        return new
        {
            project = projRef,
            output_file = saved,
            structure_text = text,
        };
    }

    [McpServerTool(Name = "step7_scan_used_addresses")]
    [Description("Scan PLC blocks to inventory all used addresses (I, Q, PIW, PQW, M, DB, T, C).")]
    public object ScanUsedAddresses(
        [Description("Optional project name or .s7p path (auto-detects open project if empty).")] string project = "",
        [Description("Optional S7 program name.")] string program = "",
        [Description("Optional offline directory containing exported .awl/.stl files.")] string awl_directory = "",
        [Description("Optional offline .sdf/.seq symbol file to annotate current symbols.")] string sdf_file = "",
        [Description("Optional area filter, e.g. ['I', 'Q', 'PIW', 'PQW'].")] string[]? areas = null)
    {
        string resolvedProj = "";
        string resolvedProg = program;
        string exportDir;
        List<ParsedBlock> parsedBlocks;

        if (!string.IsNullOrWhiteSpace(awl_directory))
        {
            exportDir = awl_directory;
            parsedBlocks = ActiveProjectContext.LoadBlocksFromDirectory(awl_directory);
            if (!string.IsNullOrWhiteSpace(project))
                (resolvedProj, resolvedProg) = _context.Resolve(project, program);
        }
        else
        {
            (resolvedProj, resolvedProg) = _context.Resolve(project, program);
            exportDir = Path.Combine(
                Path.GetTempPath(),
                "step7_classic_mcp",
                "scan",
                $"{Guid.NewGuid():N}");
            _bridge.ExportAllBlocksSource(resolvedProj, exportDir, resolvedProg, absoluteAddresses: true);
            parsedBlocks = ActiveProjectContext.LoadBlocksFromDirectory(exportDir);
        }

        var existingSymbols = _context.LoadExistingSymbols(resolvedProj, resolvedProg, sdf_file);
        IReadOnlySet<string>? areaSet = areas is { Length: > 0 }
            ? areas.Select(a => a.Trim().ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var inventory = AwlAnalyzer.BuildUsedAddressInventory(parsedBlocks, existingSymbols, areaSet);
        var unnamedCount = inventory.Count(i => string.IsNullOrEmpty(i.CurrentSymbol));

        return new
        {
            project = resolvedProj,
            awl_directory = exportDir,
            blocks_parsed = parsedBlocks.Count,
            total_used_addresses = inventory.Count,
            unnamed_addresses = unnamedCount,
            addresses = inventory,
        };
    }
}
