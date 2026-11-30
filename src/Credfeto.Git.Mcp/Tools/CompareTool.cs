using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class CompareTool : GitTool
{
    public const string DEFAULT_BASE = "origin/main";

    private static readonly SchemaProperty Base = new(
        Name: "base",
        Description: ToolDescriptions.REF + ". Defaults to origin/main",
        Required: false
    )
    {
        DefaultValue = DEFAULT_BASE,
    };

    private static readonly SchemaProperty Head = new(
        Name: "head",
        Description: ToolDescriptions.REF + ". Defaults to HEAD",
        Required: false
    )
    {
        DefaultValue = RevisionSpec.HEAD,
    };

    private readonly ToolContext _context;

    public CompareTool(ToolContext context)
        : base(
            name: ToolNames.COMPARE,
            title: "Git compare",
            description: "Compares two refs: how many commits head is ahead of and behind base, the sha of their merge base (null when they share no history), and whether head is already merged into base",
            schema: [Base, Head],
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
        string baseName = arguments.GetText(Base) ?? DEFAULT_BASE;
        string headName = arguments.GetText(Head) ?? RevisionSpec.HEAD;
        string baseSha = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: baseName,
            cancellationToken: cancellationToken
        );
        string headSha = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: headName,
            cancellationToken: cancellationToken
        );

        // base...head with --left-right prints the commits only on base, then the commits only on head
        string counts = await this._context.RunCheckedAsync(
            operation: "rev-list",
            arguments: ["rev-list", "--left-right", "--count", baseSha + "..." + headSha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );
        string[] fields = counts.Trim().Split('\t');

        CompareResponse response = new(
            Base: baseName,
            Head: headName,
            BaseSha: baseSha,
            HeadSha: headSha,
            Ahead: Count(fields[^1]),
            Behind: Count(fields[0]),
            MergeBase: await this.MergeBaseAsync(
                baseSha: baseSha,
                headSha: headSha,
                cancellationToken: cancellationToken
            ),
            Merged: await this.IsAncestorAsync(
                ancestor: headSha,
                descendant: baseSha,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.CompareResponse);
    }

    // merge-base exits 1 when the two commits share no history: an answer, not a failure
    private async ValueTask<string?> MergeBaseAsync(string baseSha, string headSha, CancellationToken cancellationToken)
    {
        GitResult result = await this._context.RunAsync(
            arguments: ["merge-base", baseSha, headSha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return result.ExitCode switch
        {
            0 => result.Output.Trim(),
            1 => null,
            _ => throw await this._context.FailureAsync(
                operation: "merge-base",
                result: result,
                cancellationToken: cancellationToken
            ),
        };
    }

    private async ValueTask<bool> IsAncestorAsync(
        string ancestor,
        string descendant,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this._context.RunAsync(
            arguments: ["merge-base", "--is-ancestor", ancestor, descendant],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw await this._context.FailureAsync(
                operation: "merge-base",
                result: result,
                cancellationToken: cancellationToken
            ),
        };
    }

    private static int Count(string value)
    {
        return int.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int count)
            ? count
            : 0;
    }
}
