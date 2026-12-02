using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.History;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class LogTool : GitTool
{
    private static readonly string[] HeadExists = ["rev-parse", "--verify", "--quiet", RevisionSpec.HEAD];

    private static readonly SchemaProperty Count = new(
        Name: "count",
        Description: "How many of the most recent commits to return",
        Required: false
    )
    {
        WholeNumber = true,
        Minimum = 1,
        Maximum = 100,
        DefaultNumber = 20,
    };

    private static readonly SchemaProperty Ref = new(
        Name: "ref",
        Description: ToolDescriptions.REF + ". The commits reachable from it are listed (HEAD when left out)",
        Required: false
    );

    private static readonly SchemaProperty NotInMain = new(
        Name: "not_in_main",
        Description: "Only the commits that are not on main (origin/main, or the local main when there is no origin/main)",
        Required: false
    )
    {
        Boolean = true,
    };

    private static readonly SchemaProperty Path = new(
        Name: "path",
        Description: "Only the commits that touch this path. " + ToolDescriptions.PATH_AT_REF,
        Required: false
    );

    private static readonly SchemaProperty Signatures = new(
        Name: "signatures",
        Description: "Add each commit's signature status (git's %G? letter: G good, B bad, U good with unknown validity, X expired, Y expired key, R revoked key, E cannot be checked, N none)",
        Required: false
    )
    {
        Boolean = true,
    };

    private readonly ToolContext _context;

    public LogTool(ToolContext context)
        : base(
            name: ToolNames.LOG,
            title: "Git log",
            description: "The most recent commits reachable from a ref (HEAD by default), newest first: full sha, author name, author date (ISO 8601) and subject, optionally with each signature status. not_in_main leaves out the commits already on main and path keeps only the commits that touch it. A branch with no commits yet gives an empty list",
            schema: [Count, Ref, NotInMain, Path, Signatures],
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
        int count = arguments.GetInteger(Count);
        string? reference = arguments.GetText(Ref);
        bool notInMain = arguments.GetBoolean(NotInMain);
        string? path = arguments.GetText(Path);
        bool signatures = arguments.GetBoolean(Signatures);

        IReadOnlyList<string> pathspec = path is null
            ? []
            : [RepositoryPath.ResolveAtRef(repositoryRoot: this._context.RepositoryRoot, path: path)];

        string? start = await this.StartAsync(reference: reference, cancellationToken: cancellationToken);
        IReadOnlyList<LogCommit> commits = start is null
            ? []
            : await this.ReadAsync(
                arguments:
                [
                    "log",
                    "--max-count=" + count.ToString(CultureInfo.InvariantCulture),
                    "--no-color",
                    "--no-show-signature",
                    "-z",
                    LogParser.FormatArgument(signatures),
                    start,
                    .. await this.ExcludeAsync(notInMain: notInMain, cancellationToken: cancellationToken),
                    "--",
                    .. pathspec,
                ],
                signatures: signatures,
                cancellationToken: cancellationToken
            );

        return JsonSerializer.Serialize(
            value: new LogResponse(Count: commits.Count, Commits: commits),
            jsonTypeInfo: GitMcpJsonContext.Default.LogResponse
        );
    }

    private async ValueTask<IReadOnlyList<LogCommit>> ReadAsync(
        IReadOnlyList<string> arguments,
        bool signatures,
        CancellationToken cancellationToken
    )
    {
        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.LOG,
            arguments: arguments,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return LogParser.Parse(output: output, signatures: signatures);
    }

    private async ValueTask<IReadOnlyList<string>> ExcludeAsync(bool notInMain, CancellationToken cancellationToken)
    {
        return notInMain
            ? ["--not", await MainBranch.FindAsync(context: this._context, cancellationToken: cancellationToken)]
            : [];
    }

    // The full sha of the commit to list from; null only when no ref was named and HEAD has no commit yet
    private async ValueTask<string?> StartAsync(string? reference, CancellationToken cancellationToken)
    {
        if (reference is not null)
        {
            return await Revisions.ResolveCommitAsync(
                context: this._context,
                revision: reference,
                cancellationToken: cancellationToken
            );
        }

        return await this.HasCommitsAsync(cancellationToken) ? RevisionSpec.HEAD : null;
    }

    private async ValueTask<bool> HasCommitsAsync(CancellationToken cancellationToken)
    {
        // --verify --quiet exits 1 with no output when HEAD has no commit yet; anything else is a real failure
        string? head = await this._context.RunOrNoneAsync(
            operation: ToolNames.LOG,
            arguments: HeadExists,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return head is not null;
    }
}
