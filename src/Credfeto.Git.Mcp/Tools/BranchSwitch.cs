using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// What the tools that move HEAD share. They only ever use git switch (never git checkout, which can also overwrite
// files), and never with --force or --discard-changes, so git still refuses to overwrite local changes
public static class BranchSwitch
{
    public static async ValueTask SwitchAsync(
        ToolContext context,
        string operation,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        _ = await context.RunCheckedAsync(
            operation: operation,
            arguments: ["switch", "--quiet", .. arguments],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );
    }

    // Where HEAD is after a switch
    public static async ValueTask<SwitchResponse> DescribeAsync(
        ToolContext context,
        string operation,
        bool created,
        CancellationToken cancellationToken
    )
    {
        string? branch = await RepositoryState.CurrentBranchAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );
        string sha = await ShaAsync(
            context: context,
            operation: operation,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );
        string? upstream = branch is null
            ? null
            : await UpstreamAsync(
                context: context,
                operation: operation,
                branch: branch,
                cancellationToken: cancellationToken
            );

        return new(
            Branch: branch,
            Detached: branch is null,
            Sha: sha,
            Created: created,
            Upstream: upstream is null ? null : ShortName(upstream)
        );
    }

    // The full sha of the commit a ref the tool built (never caller text) names
    public static async ValueTask<string> ShaAsync(
        ToolContext context,
        string operation,
        string revision,
        CancellationToken cancellationToken
    )
    {
        string sha = await context.RunCheckedAsync(
            operation: operation,
            arguments: ["rev-parse", "--verify", revision + "^{commit}"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return sha.TrimEnd('\n', '\r');
    }

    // The full name of the branch's upstream (refs/remotes/origin/<branch>), or null when it has none
    public static async ValueTask<string?> UpstreamAsync(
        ToolContext context,
        string operation,
        string branch,
        CancellationToken cancellationToken
    )
    {
        string upstream = await context.RunCheckedAsync(
            operation: operation,
            arguments: ["for-each-ref", "--format=%(upstream)", GitRefName.Branch(branch)],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string trimmed = upstream.TrimEnd('\n', '\r');

        return trimmed.Length == 0 ? null : trimmed;
    }

    // origin/<branch> for refs/remotes/origin/<branch>
    public static string ShortName(string fullRef)
    {
        return fullRef.StartsWith(value: GitRefName.REMOTES, comparisonType: StringComparison.Ordinal)
            ? fullRef[GitRefName.REMOTES.Length..]
            : fullRef;
    }
}
