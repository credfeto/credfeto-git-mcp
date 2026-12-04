using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// The refusals checked before a commit or an amend runs git commit, so a commit that the rules forbid is never started
public static class CommitPreconditions
{
    public const string NO_IDENTITY =
        "user.name, user.email and user.signingkey must all be configured before committing";

    public const string DETACHED = "HEAD is detached; switch to a branch before committing";

    public const string PROTECTED_BRANCH =
        "Commits are not made on main, master, develop or release/* branches; switch to a work branch";

    public const string OPERATION_IN_PROGRESS =
        "A rebase or merge is in progress; finish or abort it before committing";

    public const string UNMERGED = "The index has unmerged entries; resolve them before committing";

    public const string NOTHING_STAGED = "Nothing is staged; stage the changes to commit first";

    public const string STAGED_CHANGES =
        "Changes are staged, and an amend would add them to the commit; unstage them first";

    public const string NO_HEAD = "There is no commit to amend";

    public const string PUSHED =
        "HEAD is on a remote-tracking ref, so it has been pushed and its message is not changed";

    private const string RELEASE_PREFIX = "release/";

    // In the order the identity tool reports them
    private static readonly string[] IdentityKeys = ["user.name", "user.email", "user.signingkey"];

    private static readonly string[] Unmerged = ["ls-files", "--unmerged", "-z"];
    private static readonly string[] StagedQuiet = ["diff", "--cached", "--quiet"];
    private static readonly string[] HeadExists = ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"];

    private static readonly string[] OnRemote =
    [
        "for-each-ref",
        "--contains",
        "HEAD",
        "--count=1",
        "--format=%(refname)",
        "refs/remotes/",
    ];

    // Alphabetical
    private static readonly string[] ProtectedBranches = ["develop", "main", "master"];

    public static async ValueTask CheckCommitAsync(ToolContext context, CancellationToken cancellationToken)
    {
        await CheckCommonAsync(context: context, cancellationToken: cancellationToken);

        if (!await HasStagedChangesAsync(context: context, cancellationToken: cancellationToken))
        {
            throw new ToolFailedException(NOTHING_STAGED);
        }
    }

    public static async ValueTask CheckAmendAsync(ToolContext context, CancellationToken cancellationToken)
    {
        await CheckCommonAsync(context: context, cancellationToken: cancellationToken);

        _ = await context.RunOrNoneAsync(
            operation: ToolNames.AMEND_MESSAGE,
            arguments: HeadExists,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(NO_HEAD);

        string remotes = await context.RunCheckedAsync(
            operation: ToolNames.AMEND_MESSAGE,
            arguments: OnRemote,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        if (remotes.Length != 0)
        {
            throw new ToolFailedException(PUSHED);
        }

        if (await HasStagedChangesAsync(context: context, cancellationToken: cancellationToken))
        {
            throw new ToolFailedException(STAGED_CHANGES);
        }
    }

    public static bool IsProtectedBranch(string branch)
    {
        return branch.StartsWith(value: RELEASE_PREFIX, comparisonType: StringComparison.Ordinal)
            || Array.Exists(array: ProtectedBranches, match: name => StringComparer.Ordinal.Equals(x: name, y: branch));
    }

    private static async ValueTask CheckCommonAsync(ToolContext context, CancellationToken cancellationToken)
    {
        await CheckIdentityAsync(context: context, cancellationToken: cancellationToken);
        await CheckBranchAsync(context: context, cancellationToken: cancellationToken);

        string unmerged = await context.RunCheckedAsync(
            operation: ToolNames.COMMIT,
            arguments: Unmerged,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        if (unmerged.Length != 0)
        {
            throw new ToolFailedException(UNMERGED);
        }

        if (
            await RepositoryState.IsOperationInProgressAsync(
                context: context,
                operation: ToolNames.COMMIT,
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(OPERATION_IN_PROGRESS);
        }
    }

    private static async ValueTask CheckIdentityAsync(ToolContext context, CancellationToken cancellationToken)
    {
        foreach (string key in IdentityKeys)
        {
            string? value = await context.RunOrNoneAsync(
                operation: "config",
                arguments: ["config", "--get", key],
                timeout: ToolContext.LocalTimeout,
                cancellationToken: cancellationToken
            );

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ToolFailedException(NO_IDENTITY);
            }
        }
    }

    private static async ValueTask CheckBranchAsync(ToolContext context, CancellationToken cancellationToken)
    {
        string branch = await RepositoryState.CurrentBranchAsync(
            context: context,
            operation: ToolNames.COMMIT,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(DETACHED);

        if (IsProtectedBranch(branch))
        {
            throw new ToolFailedException(PROTECTED_BRANCH);
        }
    }

    // git diff --quiet exits 1 when there are differences, so "none" here means something is staged
    private static async ValueTask<bool> HasStagedChangesAsync(ToolContext context, CancellationToken cancellationToken)
    {
        string? none = await context.RunOrNoneAsync(
            operation: ToolNames.COMMIT,
            arguments: StagedQuiet,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return none is null;
    }
}
