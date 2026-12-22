namespace Step7Mcp.Core.Models;

/// <summary>
/// Represents a single entry in a Siemens STEP 7 Classic Symbol Table (.SDF / .SEQ).
/// </summary>
public sealed record SymbolEntry(
    string Symbol,
    string Address,
    string DataType,
    string Comment = ""
);
