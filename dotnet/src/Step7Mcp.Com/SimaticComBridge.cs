using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;

namespace Step7Mcp.Com;

/// <summary>
/// Direct in-process 32-bit COM bridge to Siemens STEP 7 Classic (Simatic.Simatic.1 / S7ABATCX.DLL).
/// Uses late-binding via <c>dynamic</c> so the project compiles cleanly on machines without STEP 7 installed.
/// Must be compiled and run as x86 (32-bit) on Windows.
/// </summary>
public sealed class SimaticComBridge : IStep7Bridge, IDisposable
{
    private readonly StaComRunner _sta = new();

    private T ExecuteWithSimatic<T>(Func<dynamic, T> action)
    {
        return _sta.Run(() =>
        {
            var comType = Type.GetTypeFromProgID(Step7Constants.SimaticProgId)
                ?? throw new InvalidOperationException(
                    $"COM ProgID '{Step7Constants.SimaticProgId}' is not registered. " +
                    "Ensure Siemens STEP 7 Classic is installed and this process is running as 32-bit (x86) on Windows.");

            object? raw = null;
            try
            {
                raw = Activator.CreateInstance(comType)
                    ?? throw new InvalidOperationException($"Failed to instantiate '{Step7Constants.SimaticProgId}'.");

                dynamic simatic = raw;
                simatic.UnattendedServerMode = true;
                return action(simatic);
            }
            finally
            {
                if (raw != null && Marshal.IsComObject(raw))
                {
                    try { Marshal.ReleaseComObject(raw); } catch { /* ignore release failures */ }
                }
            }
        });
    }

    public Step7HealthStatus Ping()
    {
        return ExecuteWithSimatic(simatic =>
        {
            var projCount = 0;
            try { projCount = (int)simatic.Projects.Count; } catch { }
            var unattended = SafeGetBool(simatic, "UnattendedServerMode", true);
            return new Step7HealthStatus(
                ComProgId: Step7Constants.SimaticProgId,
                ProcessBits: IntPtr.Size * 8,
                RegisteredCount: projCount,
                UnattendedMode: unattended
            );
        });
    }

    public IReadOnlyList<ProjectInfo> ListProjects()
    {
        return ExecuteWithSimatic(simatic =>
        {
            var result = new List<ProjectInfo>();
            foreach (dynamic proj in simatic.Projects)
            {
                var progNames = new List<string>();
                try
                {
                    foreach (dynamic pg in proj.Programs)
                    {
                        progNames.Add(SafeGetString(pg, "Name"));
                    }
                }
                catch { }

                result.Add(new ProjectInfo(
                    Name: SafeGetString(proj, "Name"),
                    LogPath: SafeGetString(proj, "LogPath"),
                    ProjectType: SafeGetNullableInt(proj, "Type"),
                    Comment: SafeGetString(proj, "Comment"),
                    Version: SafeGetString(proj, "Version"),
                    Programs: progNames
                ));
            }
            return (IReadOnlyList<ProjectInfo>)result;
        });
    }

    public ProgramListResult ListPrograms(string project)
    {
        return ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var all = GetAllProjectPrograms(proj);
            var items = new List<ProgramInfo>();

            foreach (var entry in all)
            {
                dynamic pg = entry.Program;
                var hasSym = false;
                try { hasSym = pg.SymbolTable != null; } catch { }

                int? addrPrio = null;
                var addrPrioLabel = "";
                try
                {
                    dynamic bc = GetBlockContainer(pg);
                    var val = SafeGetInt(bc, "AddressPriority", -1);
                    if (val >= 0)
                    {
                        addrPrio = val;
                        Step7Constants.AddressPriorityMap.TryGetValue(val, out addrPrioLabel);
                        addrPrioLabel ??= "";
                    }
                }
                catch { }

                items.Add(new ProgramInfo(
                    Name: SafeGetString(pg, "Name"),
                    LogPath: SafeGetString(pg, "LogPath"),
                    StationName: entry.StationName,
                    ModuleName: entry.ModuleName,
                    HasSymbolTable: hasSym,
                    AddressPriority: addrPrio,
                    AddressPriorityLabel: addrPrioLabel
                ));
            }

            return new ProgramListResult(
                ProjectName: SafeGetString(proj, "Name"),
                ProjectPath: SafeGetString(proj, "LogPath"),
                Programs: items
            );
        });
    }

    public IReadOnlyList<BlockInfo> ListBlocks(string project, string program = "")
    {
        return ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic bc = GetBlockContainer(pgEntry.Program);
            var blocks = new List<BlockInfo>();

            foreach (dynamic blk in bc.Next)
            {
                var ct = SafeGetInt(blk, "ConcreteType", 0);
                var bType = Step7Constants.BlockTypeMap.TryGetValue(ct, out string? mapped) ? mapped : "OTHER";

                blocks.Add(new BlockInfo(
                    Name: SafeGetString(blk, "Name"),
                    BlockType: bType,
                    ConcreteType: ct,
                    SymbolicName: SafeGetString(blk, "SymbolicName"),
                    Language: SafeGetString(blk, "Language"),
                    Size: SafeGetInt(blk, "Size", 0),
                    Author: SafeGetString(blk, "Creator"),
                    Family: SafeGetString(blk, "Family"),
                    HeaderName: SafeGetString(blk, "HeaderName"),
                    HeaderVersion: SafeGetString(blk, "HeaderVersion"),
                    Comment: SafeGetString(blk, "Comment"),
                    KnowHowProtected: SafeGetBool(blk, "KnowHowProtection", false),
                    IsEncrypted: SafeGetBool(blk, "IsEncrypted", false)
                ));
            }

            return (IReadOnlyList<BlockInfo>)blocks;
        });
    }

    public string ExportBlockSource(string project, string blockName, string outputPath, string program = "", bool absoluteAddresses = false)
    {
        return ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic bc = GetBlockContainer(pgEntry.Program);
            var targetKey = NormalizeBlockKey(blockName);

            dynamic? found = null;
            foreach (dynamic blk in bc.Next)
            {
                var bName = SafeGetString(blk, "Name");
                var bSym = SafeGetString(blk, "SymbolicName");
                if (NormalizeBlockKey(bName) == targetKey
                    || (bSym.Length > 0 && NormalizeBlockKey(bSym) == targetKey))
                {
                    found = blk;
                    break;
                }
            }

            if (found == null)
                throw new InvalidOperationException($"Block '{blockName}' not found in program '{SafeGetString(pgEntry.Program, "Name")}'.");

            EnsureParentDirectory(outputPath);
            var flags = Step7Constants.DefaultGenerateSourceFlags | (absoluteAddresses ? Step7Constants.GenerateSourceAbsoluteFlag : 0);
            found.GenerateSource(outputPath, flags);
            return outputPath;
        });
    }

    public IReadOnlyList<string> ExportAllBlocksSource(string project, string outputDir, string program = "", bool absoluteAddresses = false)
    {
        return ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic bc = GetBlockContainer(pgEntry.Program);

            Directory.CreateDirectory(outputDir);
            var exported = new List<string>();
            var flags = Step7Constants.DefaultGenerateSourceFlags | (absoluteAddresses ? Step7Constants.GenerateSourceAbsoluteFlag : 0);

            foreach (dynamic blk in bc.Next)
            {
                var ct = SafeGetInt(blk, "ConcreteType", 0);
                if (!Step7Constants.BlockTypeMap.TryGetValue(ct, out string? bType) || bType is null)
                    continue;
                if (!Step7Constants.DefaultExportBlockTypes.Contains(bType!))
                    continue;

                var bName = SafeGetString(blk, "Name");
                var safeFile = Regex.Replace(bName, @"[^A-Za-z0-9_]", "_") + ".awl";
                var filePath = Path.Combine(outputDir, safeFile);

                try
                {
                    blk.GenerateSource(filePath, flags);
                    exported.Add(filePath);
                }
                catch
                {
                    // Skip encrypted / know-how protected / non-exportable blocks
                }
            }

            return (IReadOnlyList<string>)exported;
        });
    }

    public string ExportProgramStructure(string project, string outputPath, string program = "")
    {
        return ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            EnsureParentDirectory(outputPath);
            pgEntry.Program.ExportProgramStructure(outputPath, true, 0);
            return outputPath;
        });
    }

    public ExportSymbolTableResult ExportSymbolTable(string project, string program = "")
    {
        var tempFile = Path.Combine(
            Path.GetTempPath(),
            "step7_classic_mcp",
            $"symtab_{Guid.NewGuid():N}.sdf");

        ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic? symTab = pgEntry.Program.SymbolTable;
            if (symTab == null)
                throw new InvalidOperationException($"Program '{SafeGetString(pgEntry.Program, "Name")}' has no SymbolTable.");

            EnsureParentDirectory(tempFile);
            if (File.Exists(tempFile))
                File.Delete(tempFile);

            symTab.Export(tempFile);
            return true;
        });

        var symbols = SdfParser.ReadSymbolFile(tempFile);
        return new ExportSymbolTableResult(tempFile, symbols);
    }

    public ImportSymbolTableResult ImportSymbolTable(string project, string sdfPath, string program = "", string importMode = "overwrite_operand", int addressPriority = -1)
    {
        if (!File.Exists(sdfPath))
            throw new FileNotFoundException($"Import SDF file does not exist: {sdfPath}", sdfPath);

        var importFlags = (importMode ?? "overwrite_operand").Trim().ToLowerInvariant() switch
        {
            "insert" => Step7Constants.SymbolImportInsert,
            "overwrite_name" => Step7Constants.SymbolImportOverwriteName,
            _ => Step7Constants.DefaultSymbolImportFlags,
        };

        var importedSymbols = SdfParser.ReadSymbolFile(sdfPath);
        var backupFile = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(sdfPath)) ?? Path.GetTempPath(),
            $"{Path.GetFileNameWithoutExtension(sdfPath)}_backup_{DateTime.Now:yyyyMMdd_HHmmss}.sdf");

        ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic? symTab = pgEntry.Program.SymbolTable;
            if (symTab == null)
                throw new InvalidOperationException($"Program '{SafeGetString(pgEntry.Program, "Name")}' has no SymbolTable.");

            // Always export timestamped backup before importing
            EnsureParentDirectory(backupFile);
            if (File.Exists(backupFile))
                File.Delete(backupFile);
            symTab.Export(backupFile);

            symTab.Import(sdfPath, importFlags);

            if (addressPriority >= 0)
            {
                dynamic bc = GetBlockContainer(pgEntry.Program);
                bc.AddressPriority = addressPriority;
            }

            try { simatic.Save(); } catch { }
            return true;
        });

        return new ImportSymbolTableResult(importedSymbols.Count, backupFile);
    }

    public void SetAddressPriority(string project, int priority, string program = "")
    {
        ExecuteWithSimatic(simatic =>
        {
            dynamic proj = ResolveProject(simatic, project);
            var pgEntry = ResolveProgram(proj, program);
            dynamic bc = GetBlockContainer(pgEntry.Program);
            bc.AddressPriority = priority;
            try { simatic.Save(); } catch { }
            return true;
        });
    }

    private sealed class ProgramEntry(dynamic program, string stationName, string moduleName)
    {
        public dynamic Program { get; } = program;
        public string StationName { get; set; } = stationName;
        public string ModuleName { get; set; } = moduleName;
    }

    private static string? ResolveS7pPath(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
            return null;
        if (File.Exists(inputPath))
            return Path.GetFullPath(inputPath);
        if (Directory.Exists(inputPath))
            return Directory.EnumerateFiles(inputPath, "*.s7p").FirstOrDefault();
        return null;
    }

    private static dynamic ResolveProject(dynamic simatic, string projectRef)
    {
        if (string.IsNullOrWhiteSpace(projectRef))
            throw new ArgumentException("Project name or .s7p path is required.", nameof(projectRef));

        var resolvedPath = ResolveS7pPath(projectRef);
        var resolvedDir = resolvedPath != null
            ? (Path.GetDirectoryName(resolvedPath) ?? "").TrimEnd('\\', '/')
            : projectRef.TrimEnd('\\', '/');

        foreach (dynamic proj in simatic.Projects)
        {
            var pName = SafeGetString(proj, "Name");
            var pPath = SafeGetString(proj, "LogPath").TrimEnd('\\', '/');

            if (string.Equals(pName, projectRef, StringComparison.OrdinalIgnoreCase))
                return proj;

            if (pPath.Length > 0)
            {
                if (string.Equals(pPath, resolvedDir, StringComparison.OrdinalIgnoreCase)
                    || (resolvedPath != null && string.Equals(pPath, resolvedPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                {
                    return proj;
                }
            }
        }

        var target = resolvedPath ?? projectRef;
        try
        {
            dynamic? proj = simatic.Projects.Item(target);
            if (proj != null)
                return proj;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not open STEP 7 project '{projectRef}' (tried '{target}'): {ex.Message}", ex);
        }

        throw new InvalidOperationException($"STEP 7 project '{projectRef}' not found.");
    }

    private static List<ProgramEntry> GetAllProjectPrograms(dynamic project)
    {
        var programs = new List<ProgramEntry>();
        var byKey = new Dictionary<string, ProgramEntry>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (dynamic prog in project.Programs)
            {
                var lp = SafeGetString(prog, "LogPath");
                if (lp.Length == 0) lp = SafeGetString(prog, "Name");
                if (!byKey.ContainsKey(lp))
                {
                    var entry = new ProgramEntry(prog, "", "");
                    byKey[lp] = entry;
                    programs.Add(entry);
                }
            }
        }
        catch { }

        try
        {
            foreach (dynamic station in project.Stations)
            {
                var stName = SafeGetString(station, "Name");
                dynamic? modules = SafeGetProp(station, "Modules");
                if (modules == null) continue;

                foreach (dynamic mod in modules)
                {
                    var modName = SafeGetString(mod, "Name");
                    dynamic? modProgs = SafeGetProp(mod, "Programs");
                    if (modProgs == null) continue;

                    foreach (dynamic prog in modProgs)
                    {
                        var lp = SafeGetString(prog, "LogPath");
                        if (lp.Length == 0) lp = SafeGetString(prog, "Name");
                        if (byKey.TryGetValue(lp, out ProgramEntry? existing) && existing is not null)
                        {
                            existing!.StationName = stName;
                            existing!.ModuleName = modName;
                        }
                        else
                        {
                            var entry = new ProgramEntry(prog, stName, modName);
                            byKey[lp] = entry;
                            programs.Add(entry);
                        }
                    }
                }
            }
        }
        catch { }

        return programs;
    }

    private static ProgramEntry ResolveProgram(dynamic project, string programName)
    {
        List<ProgramEntry> all = GetAllProjectPrograms(project);
        if (all.Count == 0)
            throw new InvalidOperationException($"No S7 programs found in project '{SafeGetString(project, "Name")}'.");

        if (string.IsNullOrWhiteSpace(programName))
            return all[0];

        foreach (var entry in all)
        {
            var pName = SafeGetString(entry.Program, "Name");
            var pPath = SafeGetString(entry.Program, "LogPath");
            if (string.Equals(pName, programName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(pPath, programName, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        var avail = string.Join(", ", all.Select(e => SafeGetString((object)e.Program, "Name")));
        throw new InvalidOperationException($"Program '{programName}' not found. Available programs: {avail}");
    }

    private static dynamic GetBlockContainer(dynamic program)
    {
        foreach (dynamic obj in program.Next)
        {
            var ct = SafeGetInt(obj, "ConcreteType", 0);
            var nm = SafeGetString(obj, "Name");
            if (ct == Step7Constants.BlockContainerType || string.Equals(nm, "Blocks", StringComparison.OrdinalIgnoreCase))
                return obj;
        }
        throw new InvalidOperationException($"Blocks container not found in S7 program '{SafeGetString(program, "Name")}'.");
    }

    private static string NormalizeBlockKey(string name)
        => Regex.Replace(name ?? "", @"\s+", "").ToUpperInvariant();

    private static void EnsureParentDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    private static object? SafeGetProp(object obj, string propName)
    {
        try
        {
            var type = obj.GetType();
            return type.InvokeMember(
                propName,
                System.Reflection.BindingFlags.GetProperty,
                binder: null,
                target: obj,
                args: null);
        }
        catch
        {
            return null;
        }
    }

    private static string SafeGetString(object obj, string propName)
        => SafeGetProp(obj, propName)?.ToString() ?? "";

    private static int SafeGetInt(object obj, string propName, int defaultValue)
    {
        var val = SafeGetProp(obj, propName);
        if (val == null) return defaultValue;
        try { return Convert.ToInt32(val); } catch { return defaultValue; }
    }

    private static int? SafeGetNullableInt(object obj, string propName)
    {
        var val = SafeGetProp(obj, propName);
        if (val == null) return null;
        try { return Convert.ToInt32(val); } catch { return null; }
    }

    private static bool SafeGetBool(object obj, string propName, bool defaultValue)
    {
        var val = SafeGetProp(obj, propName);
        if (val == null) return defaultValue;
        try { return Convert.ToBoolean(val); } catch { return defaultValue; }
    }

    public void Dispose() => _sta.Dispose();
}
