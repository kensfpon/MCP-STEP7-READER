using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Step7Mcp.Com;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Pdf;
using Step7Mcp.Server;
using Step7Mcp.Server.Cli;

if (args.Length > 0 && (args[0] == "--setup" || args[0] == "setup"))
{
    return SetupClientsCommand.Run(args.Skip(1).ToArray());
}

var builder = Host.CreateApplicationBuilder(args);

// MCP stdio transport uses stdout exclusively for JSON-RPC — route logs to stderr only.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services.AddSingleton<IStep7Bridge, SimaticComBridge>();
builder.Services.AddSingleton<IOpenProjectDetector, Win32OpenProjectDetector>();
builder.Services.AddSingleton<IWiringPdfService, WiringPdfService>();
builder.Services.AddSingleton<ActiveProjectContext>();

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = GuidedCoachInstructions.ServerName,
            Version = GuidedCoachInstructions.ServerVersion,
        };
        options.ServerInstructions = GuidedCoachInstructions.Text;
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
return 0;
