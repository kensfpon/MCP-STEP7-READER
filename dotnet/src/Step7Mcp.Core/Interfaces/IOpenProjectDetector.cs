using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Interfaces;

public sealed record OpenSimaticProjectInfo(
    string ProjectName,
    string ProjectPath,
    string RawWindowTitle,
    string MatchedRegisteredName = ""
);

public sealed record OpenProjectScanResult(
    bool SimaticManagerRunning,
    IReadOnlyList<OpenSimaticProjectInfo> OpenProjects,
    IReadOnlyList<string> WindowTitles
);

public interface IOpenProjectDetector
{
    OpenProjectScanResult DetectOpenProjects(IReadOnlyList<ProjectInfo>? registeredProjects = null);
}
