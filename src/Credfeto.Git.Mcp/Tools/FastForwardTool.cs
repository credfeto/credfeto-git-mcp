using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Brings the checked-out branch up to its upstream on origin, but only by moving it forward: a branch that has
// commits its upstream does not is never merged, rebased or reset
public sealed class FastForwardTool : GitTool
{
    public const string DETACHED = "HEAD is detached; switch to a branch before fast-forwarding";

    public const string NO_UPSTREAM = "The branch has no upstream; push it first, or switch to a branch that has one";

    public const string NOT_ORIGIN = "The branch's upstream is not a branch on origin";

    public const string UPSTREAM_GONE = "The branch's upstream no longer exists on origin";

    public const string NOT_FAST_FORWARD =
        "The branch has commits its upstream does not, so it cannot be fast-forwarded; it was left as it was";

    private static readonly string[] Fetch =
    [
        "fetch",
        "--quiet",
        "--prune",
        "--no-recurse-submodules",
        "--",
        ToolContext.ORIGIN,
    ];

    private readonly ToolContext _context;

    public FastForwardTool(ToolContext context)
        : base(
            name: ToolNames.FAST_FORWARD,
            title: "Git fast-forward",
            description: "Fetches origin and fast-forwards the current branch to its upstream. "
                + "Refuses a detached HEAD, a branch with no upstream on origin, and a branch that has commits its upstream does not; it never merges, rebases or resets. "
                + "git refuses when the update would overwrite local changes; they are never discarded. "
                + "A refusal has git's exit code and a file with its error output. There are no parameters",
            schema: [],
            hints: new(ReadOnly: false, OpenWorld: true, Destructive: false, Idempotent: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string branch = await RepositoryState.CurrentBranchAsync(
            context: this._context,
            operation: ToolNames.FAST_FORWARD,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(DETACHED);

        string upstream = await this.OriginUpstreamAsync(branch: branch, cancellationToken: cancellationToken);

        string oldSha = await this.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        string newSha = await this.ShaAsync(revision: upstream, cancellationToken: cancellationToken);

        bool updated = !await this.IsAncestorAsync(
            ancestor: newSha,
            descendant: oldSha,
            cancellationToken: cancellationToken
        );

        if (updated)
        {
            await this.MoveForwardAsync(oldSha: oldSha, newSha: newSha, cancellationToken: cancellationToken);
        }

        FastForwardResponse response = new(
            Branch: branch,
            Upstream: BranchSwitch.ShortName(upstream),
            OldSha: oldSha,
            NewSha: updated ? newSha : oldSha,
            Updated: updated
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.FastForwardResponse);
    }

    // The branch's upstream (refs/remotes/origin/...), fetched so it is origin's branch as it is now
    private async ValueTask<string> OriginUpstreamAsync(string branch, CancellationToken cancellationToken)
    {
        string upstream = await BranchSwitch.UpstreamAsync(
            context: this._context,
            operation: ToolNames.FAST_FORWARD,
            branch: branch,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(NO_UPSTREAM);

        if (
            !upstream.StartsWith(
                value: GitRefName.REMOTES + ToolContext.ORIGIN + "/",
                comparisonType: StringComparison.Ordinal
            )
        )
        {
            throw new ToolFailedException(NOT_ORIGIN);
        }

        await this._context.RequireOriginAsync(cancellationToken);

        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.FAST_FORWARD,
            arguments: Fetch,
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        return await GitRefs.ExistsAsync(
            git: this._context.CreateGit(),
            fullRef: upstream,
            cancellationToken: cancellationToken
        )
            ? upstream
            : throw new ToolFailedException(UPSTREAM_GONE);
    }

    private async ValueTask MoveForwardAsync(string oldSha, string newSha, CancellationToken cancellationToken)
    {
        if (!await this.IsAncestorAsync(ancestor: oldSha, descendant: newSha, cancellationToken: cancellationToken))
        {
            throw new ToolFailedException(NOT_FAST_FORWARD);
        }

        // --no-autostash so a merge.autoStash setting cannot set local changes aside: git refuses instead
        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.FAST_FORWARD,
            arguments: ["merge", "--ff-only", "--quiet", "--no-autostash", newSha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<string> ShaAsync(string revision, CancellationToken cancellationToken)
    {
        return BranchSwitch.ShaAsync(
            context: this._context,
            operation: ToolNames.FAST_FORWARD,
            revision: revision,
            cancellationToken: cancellationToken
        );
    }

    // git merge-base --is-ancestor exits 0 when it is and 1 when it is not
    private async ValueTask<bool> IsAncestorAsync(
        string ancestor,
        string descendant,
        CancellationToken cancellationToken
    )
    {
        string? output = await this._context.RunOrNoneAsync(
            operation: ToolNames.FAST_FORWARD,
            arguments: ["merge-base", "--is-ancestor", ancestor, descendant],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return output is not null;
    }
}
