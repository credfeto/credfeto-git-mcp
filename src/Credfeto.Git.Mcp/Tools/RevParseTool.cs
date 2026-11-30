using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class RevParseTool : GitTool
{
    private static readonly SchemaProperty Ref = new(Name: "ref", Description: ToolDescriptions.REF, Required: true);

    private readonly ToolContext _context;

    public RevParseTool(ToolContext context)
        : base(
            name: ToolNames.REV_PARSE,
            title: "Git rev-parse",
            description: "The full and short sha of the commit a ref points at",
            schema: [Ref],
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
        string sha = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: arguments.GetText(Ref),
            cancellationToken: cancellationToken
        );
        string shortSha = await this._context.RunCheckedAsync(
            operation: ToolNames.REV_PARSE,
            arguments: ["rev-parse", "--short", sha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(
            value: new RevParseResponse(Sha: sha, ShortSha: shortSha.Trim()),
            jsonTypeInfo: GitMcpJsonContext.Default.RevParseResponse
        );
    }
}
