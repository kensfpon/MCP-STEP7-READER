using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Step7Mcp.Server.Cli;

/// <summary>
/// Built-in CLI helper (<c>step7-classic-mcp.exe --setup --client ...</c>) to configure
/// Codex, Claude Desktop, Claude Code, Antigravity, or Cursor safely with .bak backups.
/// </summary>
public static class SetupClientsCommand
{
    public static readonly string[] SupportedClients =
    [
        "codex", "claude-desktop", "claude-code", "antigravity", "cursor",
    ];

    public static int Run(string[] args)
    {
        string? client = null;
        var serverName = "step7-classic";
        var dryRun = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--client" when i + 1 < args.Length:
                    client = args[++i].Trim().ToLowerInvariant();
                    break;
                case "--server-name" when i + 1 < args.Length:
                    serverName = args[++i].Trim();
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
            }
        }

        if (string.IsNullOrEmpty(client) || (client != "all" && !SupportedClients.Contains(client)))
        {
            Console.Error.WriteLine(
                $"Usage: step7-classic-mcp --setup --client <{string.Join("|", SupportedClients)}|all> [--server-name step7-classic] [--dry-run]");
            return 2;
        }

        var exePath = Environment.ProcessPath ?? AppContext.BaseDirectory;
        var targets = client == "all" ? SupportedClients : [client];

        foreach (var target in targets)
        {
            var configPath = GetClientConfigPath(target);
            var existing = File.Exists(configPath) ? File.ReadAllText(configPath) : "";
            var updated = target == "codex"
                ? UpsertCodexToml(existing, serverName, exePath)
                : UpsertJsonConfig(existing, serverName, exePath, includeTypeStdio: target == "claude-code");

            var label = dryRun ? "[DRY-RUN]" : "[UPDATED]";
            Console.WriteLine($"{label} {target} -> {configPath}");

            if (dryRun)
            {
                Console.WriteLine(updated);
                continue;
            }

            var dir = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(configPath))
            {
                var bakPath = configPath + ".bak";
                File.Copy(configPath, bakPath, overwrite: true);
                Console.WriteLine($"  Backup saved: {bakPath}");
            }

            File.WriteAllText(configPath, updated);
        }

        return 0;
    }

    public static string GetClientConfigPath(string client)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrEmpty(appData))
            appData = Path.Combine(home, "AppData", "Roaming");

        return client switch
        {
            "codex" => Path.Combine(home, ".codex", "config.toml"),
            "claude-desktop" => Path.Combine(appData, "Claude", "claude_desktop_config.json"),
            "claude-code" => Path.Combine(home, ".claude.json"),
            "antigravity" => Path.Combine(home, ".gemini", "config", "mcp_config.json"),
            "cursor" => Path.Combine(home, ".cursor", "mcp.json"),
            _ => throw new ArgumentException($"Unsupported client: {client}", nameof(client)),
        };
    }

    private static string UpsertCodexToml(string existingText, string serverName, string commandPath)
    {
        var cmdClean = OperatingSystem.IsWindows() ? commandPath.Replace('\\', '/') : commandPath;
        var escaped = cmdClean.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var block =
            $"[mcp_servers.{serverName}]\n" +
            $"command = \"{escaped}\"\n" +
            "args = []\n" +
            "startup_timeout_sec = 30\n" +
            "tool_timeout_sec = 300\n";

        var pattern = new Regex(
            $@"(?ms)^\[mcp_servers\.{Regex.Escape(serverName)}\]\s*\r?\n.*?(?=^\[|\z)");

        if (pattern.IsMatch(existingText))
        {
            var replaced = pattern.Replace(existingText, block.TrimEnd() + "\n\n", 1);
            return replaced.TrimEnd() + "\n";
        }

        var trimmed = existingText.TrimEnd();
        return trimmed.Length == 0 ? block : trimmed + "\n\n" + block;
    }

    private static string UpsertJsonConfig(string existingText, string serverName, string commandPath, bool includeTypeStdio)
    {
        var root = string.IsNullOrWhiteSpace(existingText)
            ? new JsonObject()
            : (JsonNode.Parse(existingText)?.AsObject() ?? new JsonObject());

        var servers = root["mcpServers"]?.AsObject() ?? new JsonObject();
        var entry = new JsonObject();
        if (includeTypeStdio)
            entry["type"] = "stdio";
        entry["command"] = commandPath;
        entry["args"] = new JsonArray();

        servers[serverName] = entry;
        root["mcpServers"] = servers;

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }
}
