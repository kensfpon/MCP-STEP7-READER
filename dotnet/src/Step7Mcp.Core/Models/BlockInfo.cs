namespace Step7Mcp.Core.Models;

public sealed record BlockInfo(
    string Name,
    string BlockType,
    int? ConcreteType = null,
    string SymbolicName = "",
    string Language = "",
    int Size = 0,
    string Author = "",
    string Family = "",
    string HeaderName = "",
    string HeaderVersion = "",
    string Comment = "",
    bool KnowHowProtected = false,
    bool IsEncrypted = false
);
