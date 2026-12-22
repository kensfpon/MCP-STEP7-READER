using System.Runtime.InteropServices;
using System.Text;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Com;

/// <summary>
/// Detects currently open STEP 7 Classic project(s) from SIMATIC Manager (S7tgtopx.exe)
/// using Win32 EnumWindows / EnumChildWindows P/Invoke.
/// </summary>
public sealed class Win32OpenProjectDetector : IOpenProjectDetector
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;

    private static readonly HashSet<string> TargetProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "s7tgtopx.exe", "s7kafapx.exe", "s7sympax.exe",
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("psapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleBaseNameW(IntPtr hProcess, IntPtr hModule, StringBuilder lpBaseName, uint nSize);

    public OpenProjectScanResult DetectOpenProjects(IReadOnlyList<ProjectInfo>? registeredProjects = null)
    {
        if (!OperatingSystem.IsWindows())
            return new OpenProjectScanResult(false, Array.Empty<OpenSimaticProjectInfo>(), Array.Empty<string>());

        var pidNameCache = new Dictionary<uint, string>();
        var s7Pids = new SortedSet<int>();
        var windows = new List<(int Pid, string Title, bool IsMainWindow)>();
        var mainHwnds = new List<(int Pid, IntPtr Hwnd)>();

        string GetProcName(uint pid)
        {
            if (pidNameCache.TryGetValue(pid, out var cached))
                return cached;

            var name = "";
            var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero)
                handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, pid);

            if (handle != IntPtr.Zero)
            {
                try
                {
                    var buf = new StringBuilder(512);
                    var size = buf.Capacity;
                    if (QueryFullProcessImageNameW(handle, 0, buf, ref size))
                    {
                        name = Path.GetFileName(buf.ToString());
                    }
                    else if (GetModuleBaseNameW(handle, IntPtr.Zero, buf, (uint)buf.Capacity) > 0)
                    {
                        name = buf.ToString();
                    }
                }
                finally
                {
                    CloseHandle(handle);
                }
            }

            pidNameCache[pid] = name;
            return name;
        }

        static string GetWindowText(IntPtr hWnd)
        {
            var len = GetWindowTextLengthW(hWnd);
            if (len <= 0) return "";
            var buf = new StringBuilder(len + 1);
            _ = GetWindowTextW(hWnd, buf, buf.Capacity);
            return buf.ToString().Trim();
        }

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            var procName = GetProcName(pid);
            if (TargetProcesses.Contains(procName))
            {
                var isMain = string.Equals(procName, "s7tgtopx.exe", StringComparison.OrdinalIgnoreCase);
                if (isMain)
                    s7Pids.Add((int)pid);

                var title = GetWindowText(hWnd);
                if (title.Length > 0)
                    windows.Add(((int)pid, title, isMain));

                if (isMain)
                    mainHwnds.Add(((int)pid, hWnd));
            }
            return true;
        }, IntPtr.Zero);

        foreach (var (pid, parentHwnd) in mainHwnds)
        {
            var childTitles = new List<string>();
            EnumChildWindows(parentHwnd, (chWnd, _) =>
            {
                if (!IsWindowVisible(chWnd))
                    return true;
                var title = GetWindowText(chWnd);
                if (title.Length > 0 && title.Contains(" -- ", StringComparison.Ordinal))
                    childTitles.Add(title);
                return true;
            }, IntPtr.Zero);

            foreach (var ct in childTitles)
                windows.Add((pid, ct, false));
        }

        return OpenProjectTitleParser.BuildScanResult(s7Pids.ToList(), windows, registeredProjects);
    }
}
