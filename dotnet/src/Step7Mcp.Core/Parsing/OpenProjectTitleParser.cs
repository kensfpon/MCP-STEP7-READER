using System.Text.RegularExpressions;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Parsing;

/// <summary>
/// Cross-platform window title parser and project matcher for SIMATIC Manager (S7tgtopx.exe).
/// </summary>
public static class OpenProjectTitleParser
{
    private static readonly Regex MainTitleBracketRegex = new(
        @"SIMATIC\s+Manager\s*-\s*\[(.+)\]\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MainTitlePlainRegex = new(
        @"SIMATIC\s+Manager\s*-\s*(.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ViewSuffixRegex = new(
        @"\s*\((?:Component\s+view|Plant\s+view|Process\s+object\s+view|" +
        @"Komponentensicht|Technologische\s+Sicht|Prozessobjektsicht|" +
        @"Online|Offline)\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EditorTitleRegex = new(
        @"\[.+?--\s*([^\\/\[\]]+)\\",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DrivePathRegex = new(@"^[A-Za-z]:\\", RegexOptions.Compiled);

    private static readonly HashSet<string> IgnoredBareTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "simatic manager", "step 7", "simatic",
    };

    public static (string ProjectName, string ProjectPath)? ParseWindowTitle(string title)
    {
        var cleaned = (title ?? "").Trim();
        if (cleaned.Length == 0 || IgnoredBareTitles.Contains(cleaned))
            return null;

        var inner = cleaned;
        var mBr = MainTitleBracketRegex.Match(cleaned);
        if (mBr.Success)
        {
            inner = mBr.Groups[1].Value.Trim();
        }
        else if (cleaned.StartsWith("simatic manager", StringComparison.OrdinalIgnoreCase))
        {
            var mPl = MainTitlePlainRegex.Match(cleaned);
            if (!mPl.Success)
                return null;
            inner = mPl.Groups[1].Value.Trim();
        }

        if (inner.Contains(" -- ", StringComparison.Ordinal))
        {
            var parts = inner.Split(" -- ", 2);
            var leftClean = ViewSuffixRegex.Replace(parts[0], "").Trim();
            var rightClean = parts[1].Trim();

            // Guard against "FC1 -- Project\Station\..." from LAD/STL/FBD editor
            if (rightClean.Contains('\\')
                && !DrivePathRegex.IsMatch(rightClean)
                && !rightClean.StartsWith("\\\\", StringComparison.Ordinal))
            {
                var projPart = rightClean.Split('\\', 2)[0].Trim();
                return projPart.Length > 0 ? (projPart, "") : null;
            }

            return leftClean.Length > 0 ? (leftClean, rightClean) : null;
        }

        if (mBr.Success)
        {
            var nameClean = ViewSuffixRegex.Replace(inner, "").Trim();
            if (nameClean.Length > 0 && !nameClean.StartsWith("open ", StringComparison.OrdinalIgnoreCase))
                return (nameClean, "");
        }

        var mEd = EditorTitleRegex.Match(cleaned);
        if (mEd.Success)
            return (mEd.Groups[1].Value.Trim(), "");

        return null;
    }

    public static string NormalizeWindowsPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        return path.Trim().TrimEnd('\\', '/').Replace('/', '\\').ToLowerInvariant();
    }

    public static (string MatchedName, string MatchedPath) ResolveProjectMatch(
        string projName,
        string projPath,
        IEnumerable<ProjectInfo> registeredProjects)
    {
        var regList = registeredProjects.ToList();
        var normP = NormalizeWindowsPath(projPath);

        // 1. Exact folder path match
        if (normP.Length > 0)
        {
            foreach (var reg in regList)
            {
                var regNorm = NormalizeWindowsPath(reg.LogPath);
                if (regNorm.Length == 0)
                    continue;

                if (regNorm == normP)
                    return (reg.Name, reg.LogPath);

                if (normP.EndsWith(".s7p", StringComparison.OrdinalIgnoreCase))
                {
                    var lastSlash = normP.LastIndexOf('\\');
                    if (lastSlash > 0 && normP[..lastSlash] == regNorm)
                        return (reg.Name, reg.LogPath);
                }
            }
        }

        // 2. Exact project name match
        var nameTrim = projName.Trim();
        foreach (var reg in regList)
        {
            if (string.Equals(reg.Name.Trim(), nameTrim, StringComparison.OrdinalIgnoreCase))
                return (reg.Name, reg.LogPath);
        }

        // 3. Direct .s7p check on disk (Windows hosts)
        if (!string.IsNullOrWhiteSpace(projPath) && Path.Exists(projPath))
        {
            if (File.Exists(projPath) && projPath.EndsWith(".s7p", StringComparison.OrdinalIgnoreCase))
                return (projName, projPath);

            if (Directory.Exists(projPath))
            {
                var s7p = Directory.EnumerateFiles(projPath, "*.s7p").FirstOrDefault();
                if (s7p != null)
                    return (projName, s7p);
            }
        }

        return ("", "");
    }

    public static OpenProjectScanResult BuildScanResult(
        IReadOnlyList<int> runningPids,
        IReadOnlyList<(int Pid, string Title, bool IsMainWindow)> windowEntries,
        IReadOnlyList<ProjectInfo>? registeredProjects = null)
    {
        var regList = registeredProjects ?? Array.Empty<ProjectInfo>();
        var openProjects = new List<OpenSimaticProjectInfo>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (_, title, _) in windowEntries)
        {
            var parsed = ParseWindowTitle(title);
            if (parsed == null)
                continue;

            var (pName, pPath) = parsed.Value;
            var (matchedName, matchedPath) = ResolveProjectMatch(pName, pPath, regList);
            var key = NormalizeWindowsPath(matchedPath.Length > 0 ? matchedPath : pPath);
            if (key.Length == 0)
                key = (matchedName.Length > 0 ? matchedName : pName).ToLowerInvariant();

            if (!seenKeys.Add(key))
                continue;

            openProjects.Add(new OpenSimaticProjectInfo(
                ProjectName: matchedName.Length > 0 ? matchedName : pName,
                ProjectPath: matchedPath.Length > 0 ? matchedPath : pPath,
                RawWindowTitle: title,
                MatchedRegisteredName: matchedName
            ));
        }

        return new OpenProjectScanResult(
            SimaticManagerRunning: runningPids.Count > 0 || windowEntries.Count > 0,
            OpenProjects: openProjects,
            WindowTitles: windowEntries.Select(w => w.Title).ToList()
        );
    }
}
