using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Status;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// The state the tools that change history check before they run git: the branch that is checked out, and whether a
// rebase or merge is part way through
public static class RepositoryState
{
    private static readonly string[] SymbolicHead = ["symbolic-ref", "--quiet", "HEAD"];
    private static readonly string[] GitDirectory = ["rev-parse", "--absolute-git-dir"];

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
        string gitDirectory = await context.RunCheckedAsync(
            operation: operation,
            arguments: GitDirectory,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.TrimEnd('\n', '\r'),
            cancellationToken: cancellationToken
        )
            is not null;
    }
}
