namespace Step7Mcp.Core.Models;

public sealed record PdfPageSummary(
    int PageNumber,
    int Score,
    IReadOnlyList<string>? MatchedKeywords = null,
    IReadOnlyList<string>? DetectedAddresses = null,
    string TextSnippet = "",
    bool IsLikelyScanned = false
)
{
    public IReadOnlyList<string> MatchedKeywords { get; init; } = MatchedKeywords ?? Array.Empty<string>();
    public IReadOnlyList<string> DetectedAddresses { get; init; } = DetectedAddresses ?? Array.Empty<string>();
}

public sealed record PdfIoCandidate(
    string Address,
    string Symbol,
    string DataType = "",
    string Comment = "",
    string DeviceTag = "",
    int? PageNumber = null,
    string Confidence = "high"
);

public static class RenameStatus
{
    public const string Create = "create";
    public const string Rename = "rename";
    public const string UpdateComment = "update_comment";
    public const string Unchanged = "unchanged";
    public const string Conflict = "conflict";
}

public sealed record RenameAction(
    string Address,
    string OldSymbol,
    string NewSymbol,
    string DataType,
    string OldComment,
    string NewComment,
    string Status,
    bool UsedInPlc = false,
    IReadOnlyList<string>? UsedInBlocks = null,
    IReadOnlyList<string>? Warnings = null
)
{
    public IReadOnlyList<string> UsedInBlocks { get; init; } = UsedInBlocks ?? Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Warnings ?? Array.Empty<string>();
}

public sealed record RenameDiffReport(
    int TotalCandidates,
    int CreateCount,
    int RenameCount,
    int UpdateCommentCount,
    int UnchangedCount,
    int ConflictCount,
    int MatchedUsedPlcAddresses,
    IReadOnlyList<string>? UnmappedUsedPlcAddresses = null,
    IReadOnlyList<string>? SparePdfAddressesNotInPlc = null,
    IReadOnlyList<RenameAction>? Actions = null,
    IReadOnlyList<string>? Warnings = null
)
{
    public IReadOnlyList<string> UnmappedUsedPlcAddresses { get; init; } = UnmappedUsedPlcAddresses ?? Array.Empty<string>();
    public IReadOnlyList<string> SparePdfAddressesNotInPlc { get; init; } = SparePdfAddressesNotInPlc ?? Array.Empty<string>();
    public IReadOnlyList<RenameAction> Actions { get; init; } = Actions ?? Array.Empty<RenameAction>();
    public IReadOnlyList<string> Warnings { get; init; } = Warnings ?? Array.Empty<string>();
}
