using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Diff;
using Credfeto.Git.Mcp.History;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class ShowCommitTool : GitTool
{
    public const string PATCH_FILE = "show_commit.patch";

    // No colour, and no external diff or textconv programs from the repository's configuration. A merge commit is
    // compared with its first parent, the change it brought to the branch it was merged into
    private static readonly string[] Common =
    [
        "show",
        "--no-color",
        "--no-ext-diff",
        "--no-textconv",
        "--no-show-signature",
        "--diff-merges=first-parent",
        "-M",
    ];

    private static readonly SchemaProperty Ref = new(Name: "ref", Description: ToolDescriptions.REF, Required: true);

    private readonly ToolContext _context;

    public ShowCommitTool(ToolContext context)
        : base(
            name: ToolNames.SHOW_COMMIT,
            title: "Git show commit",
            description: "A commit: full sha, author name, author date (ISO 8601), signature status (git's %G? letter: G good, B bad, U good with unknown validity, X expired, Y expired key, R revoked key, E cannot be checked, N none), subject, body, and each changed file with its insertions and deletions (at most 200 files listed) plus the totals. A merge commit is compared with its first parent. The full patch is written to a file whose path is returned",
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
        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: arguments.GetText(Ref),
            cancellationToken: cancellationToken
        );
        CommitHeader header = await this.ReadHeaderAsync(commit: commit, cancellationToken: cancellationToken);
        string numstat = await this._context.RunCheckedAsync(
            operation: ToolNames.SHOW_COMMIT,
            arguments: [.. Common, "--numstat", "-z", "--format=", commit, "--"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<DiffFile> files = NumstatParser.Parse(numstat);
        string? patchFile =
            files.Count == 0
                ? null
                : await this._context.RunToFileCheckedAsync(
                    operation: ToolNames.SHOW_COMMIT,
                    arguments: [.. Common, "--patch", commit, "--"],
                    fileName: PATCH_FILE,
                    cancellationToken: cancellationToken
                );

        ShowCommitResponse response = new(
            Sha: header.Sha,
            Author: header.Author,
            Date: header.Date,
            Signature: header.Signature,
            Subject: header.Subject,
            Body: header.Body,
            FileCount: files.Count,
            Insertions: files.Sum(static file => file.Insertions ?? 0),
            Deletions: files.Sum(static file => file.Deletions ?? 0),
            Files: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            PatchFile: patchFile
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.ShowCommitResponse);
    }

    private async ValueTask<CommitHeader> ReadHeaderAsync(string commit, CancellationToken cancellationToken)
    {
        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.SHOW_COMMIT,
            arguments: [.. Common, "--no-patch", CommitHeaderParser.FORMAT, commit, "--"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return CommitHeaderParser.Parse(output)
            ?? throw new ToolFailedException("git show returned a commit that could not be read");
    }
}
