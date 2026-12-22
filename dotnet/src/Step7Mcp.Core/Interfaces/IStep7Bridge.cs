using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Interfaces;

public sealed record Step7HealthStatus(
    string ComProgId,
    int ProcessBits,
    int RegisteredCount,
    bool UnattendedMode
);

public sealed record ProgramListResult(
    string ProjectName,
    string ProjectPath,
    IReadOnlyList<ProgramInfo> Programs
);

public sealed record ExportSymbolTableResult(
    string OutputPath,
    IReadOnlyList<SymbolEntry> Symbols
);

public sealed record ImportSymbolTableResult(
    int ImportedCount,
    string OutputPath
);

public interface IStep7Bridge
{
    Step7HealthStatus Ping();
    IReadOnlyList<ProjectInfo> ListProjects();
    ProgramListResult ListPrograms(string project);
    IReadOnlyList<BlockInfo> ListBlocks(string project, string program = "");
    string ExportBlockSource(string project, string blockName, string outputPath, string program = "", bool absoluteAddresses = false);
    IReadOnlyList<string> ExportAllBlocksSource(string project, string outputDir, string program = "", bool absoluteAddresses = false);
    string ExportProgramStructure(string project, string outputPath, string program = "");
    ExportSymbolTableResult ExportSymbolTable(string project, string program = "");
    ImportSymbolTableResult ImportSymbolTable(string project, string sdfPath, string program = "", string importMode = "overwrite_operand", int addressPriority = -1);
    void SetAddressPriority(string project, int priority, string program = "");
}
