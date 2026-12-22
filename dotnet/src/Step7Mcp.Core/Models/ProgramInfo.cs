namespace Step7Mcp.Core.Models;

public sealed record ProgramInfo(
    string Name,
    string LogPath,
    string StationName = "",
    string ModuleName = "",
    bool HasSymbolTable = false,
    int? AddressPriority = null,
    string AddressPriorityLabel = ""
);
