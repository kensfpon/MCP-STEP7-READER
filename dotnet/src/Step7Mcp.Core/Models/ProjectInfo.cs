namespace Step7Mcp.Core.Models;

public sealed record ProjectInfo(
    string Name,
    string LogPath,
    int? ProjectType = null,
    string Comment = "",
    string Version = "",
    IReadOnlyList<string>? Programs = null
)
{
    public IReadOnlyList<string> Programs { get; init; } = Programs ?? Array.Empty<string>();
}
