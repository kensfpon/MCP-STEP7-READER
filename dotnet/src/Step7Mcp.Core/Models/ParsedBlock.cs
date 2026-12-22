namespace Step7Mcp.Core.Models;

public sealed record DbField(
    string Name,
    string DataType,
    string InitialValue = "",
    string Comment = "",
    string Section = "STRUCT"
);

public sealed class ParsedBlock
{
    public required string BlockType { get; init; } // OB, FB, FC, DB, UDT
    public int? BlockNumber { get; init; }
    public required string RawIdentifier { get; init; } // e.g. "FC 1" or "\"MY_FC\""
    public string Title { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Family { get; set; } = "";
    public string NameHeader { get; set; } = "";
    public string Comment { get; set; } = "";
    public bool IsInstanceDb { get; set; }
    public string InstanceOf { get; set; } = "";
    public List<DbField> Inputs { get; } = new();
    public List<DbField> Outputs { get; } = new();
    public List<DbField> InOuts { get; } = new();
    public List<DbField> Statics { get; } = new();
    public List<DbField> Temps { get; } = new();
    public List<DbField> DbFields { get; } = new();
    public List<string> CalledBlocks { get; } = new();
    public List<string> UsedAddresses { get; } = new();
    public int NetworkCount { get; set; }
    public string RawSource { get; init; } = "";
}

public sealed record UsedAddressInfo(
    string Address,
    string Area,
    string InferredDataType,
    IReadOnlyList<string> UsedInBlocks,
    int OccurrenceCount = 0,
    string CurrentSymbol = "",
    string CurrentComment = ""
);
