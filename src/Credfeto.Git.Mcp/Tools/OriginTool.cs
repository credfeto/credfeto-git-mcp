using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class OriginTool : GitTool
{
    // The URL as configured: url.<base>.insteadOf rewrites are not applied, so the answer names the repository the
    // configuration names
    private static readonly string[] Url = ["config", "--get", "remote." + ToolContext.ORIGIN + ".url"];

    private readonly ToolContext _context;

    public OriginTool(ToolContext context)
        : base(
            name: ToolNames.ORIGIN,
            title: "Git origin",
            description: "The host, owner and repository name of the origin remote, read from its configured URL (ssh, https, scp-style host:path or a local path; host and owner are null for a local path). User info and the URL itself are never returned",
            schema: [],
            hints: ToolHints.LocalReadOnly
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this._context.RunAsync(
            arguments: Url,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string url = result.ExitCode switch
        {
            0 => result.Output,
            1 => throw new ToolFailedException(ToolContext.NO_ORIGIN),
            _ => throw await this._context.FailureAsync(
                operation: "config",
                result: result,
                cancellationToken: cancellationToken
            ),
        };

        OriginResponse response = OriginUrl.Parse(url)
            ?? throw new ToolFailedException("The origin URL could not be read");

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.OriginResponse);
    }
}
