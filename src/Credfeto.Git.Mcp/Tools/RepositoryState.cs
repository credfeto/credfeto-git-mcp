using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Status;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// The state the tools that change history check before they run git: the branch that is checked out, and whether a
// rebase or merge is part way through
public static class RepositoryState
{
    private static readonly string[] SymbolicHead = ["symbolic-ref", "--quiet", "HEAD"];
    private static readonly string[] GitDirectory = ["rev-parse", "--absolute-git-dir"];
    private static readonly string[] Conflicted = ["diff", "--name-only", "--diff-filter=U", "-z"];

    // The name of the checked-out branch, or null when HEAD is detached
    public static async ValueTask<string?> CurrentBranchAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string? head = await context.RunOrNoneAsync(
            operation: operation,
            arguments: SymbolicHead,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string fullRef = head?.TrimEnd('\n', '\r') ?? string.Empty;

        return fullRef.StartsWith(value: GitRefName.HEADS, comparisonType: StringComparison.Ordinal)
            ? fullRef[GitRefName.HEADS.Length..]
            : null;
    }

    public static async ValueTask<bool> IsOperationInProgressAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        return await OperationAsync(context: context, operation: operation, cancellationToken: cancellationToken)
            is not null;
    }

    // The rebase or merge that has stopped part way, or null when there is none
    public static async ValueTask<StatusOperation?> OperationAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string gitDirectory = await context.RunCheckedAsync(
            operation: operation,
            arguments: GitDirectory,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.TrimEnd('\n', '\r'),
            cancellationToken: cancellationToken
        );
    }

    // The paths left unmerged by a rebase, merge or stash pop that stopped on conflicts
    public static async ValueTask<IReadOnlyList<string>> ConflictedFilesAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string names = await context.RunCheckedAsync(
            operation: operation,
            arguments: Conflicted,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return names.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries);
    }

    // git merge-base --is-ancestor exits 0 when it is and 1 when it is not
    public static async ValueTask<bool> IsAncestorAsync(
        ToolContext context,
        string operation,
        string ancestor,
        string descendant,
        CancellationToken cancellationToken
    )
    {
        string? output = await context.RunOrNoneAsync(
            operation: operation,
            arguments: ["merge-base", "--is-ancestor", ancestor, descendant],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return output is not null;
    }
}
