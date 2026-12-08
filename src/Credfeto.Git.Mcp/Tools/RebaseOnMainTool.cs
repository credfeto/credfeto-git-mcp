using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Rebases the checked-out work branch onto origin/main as just fetched, with the repository's hooks. Only a branch
// whose commits on origin are exactly the local ones is rebased, so nothing pushed by someone else is rewritten
public sealed class RebaseOnMainTool : GitTool
{
    public const string DETACHED = "HEAD is detached; switch to a branch before rebasing";

    public const string PROTECTED_BRANCH =
        "main, master, develop and release/* branches are not rebased; switch to a work branch";

    public const string OPERATION_IN_PROGRESS =
        "A rebase or merge is in progress; continue or abort it before starting another";

    public const string DIFFERS_FROM_ORIGIN =
        "The branch is not where origin's branch is; push or fast-forward it first, so a rebase rewrites only commits origin already has";

    public const string NO_ORIGIN_MAIN = "origin has no main branch to rebase onto";

    private readonly ToolContext _context;

    public RebaseOnMainTool(ToolContext context)
        : base(
            name: ToolNames.REBASE_ON_MAIN,
            title: "Git rebase on main",
            description: "Fetches origin and rebases the current branch onto origin/main, running the repository's hooks. "
                + "Refuses main, master, develop and release/*, a detached HEAD, a rebase or merge in progress, and a branch that is not where origin's branch of the same name is. "
                + "Returns up_to_date when origin/main has nothing new, rebased with the new HEAD and whether a push needs force_with_lease, "
                + "or conflict with the unmerged files and the step it stopped at, leaving the rebase in progress for rebase_continue or rebase_abort. "
                + "Never interactive. There are no parameters",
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
        string branch = await this.CheckBranchAsync(cancellationToken);

        await this.FetchAsync(cancellationToken);
        await this.CheckSameAsOriginAsync(branch: branch, cancellationToken: cancellationToken);

        string main = await this.OriginMainAsync(cancellationToken);
        string head = await RebaseSteps.HeadAsync(
            context: this._context,
            operation: ToolNames.REBASE_ON_MAIN,
            cancellationToken: cancellationToken
        );

        if (
            await RepositoryState.IsAncestorAsync(
                context: this._context,
                operation: ToolNames.REBASE_ON_MAIN,
                ancestor: main,
                descendant: head,
                cancellationToken: cancellationToken
            )
        )
        {
            return UpToDate(branch: branch, head: head);
        }

        // --merge, --no-autosquash and --no-autostash so no rebase.* or other setting can make it interactive, reorder
        // the commits or set local changes aside: git refuses instead
        return await RebaseSteps.RunAsync(
            context: this._context,
            operation: ToolNames.REBASE_ON_MAIN,
            branch: branch,
            arguments: ["rebase", "--merge", "--no-autosquash", "--no-autostash", main],
            cancellationToken: cancellationToken
        );
    }

    // A rebase in progress is checked first, because HEAD is detached while one is
    private async ValueTask<string> CheckBranchAsync(CancellationToken cancellationToken)
    {
        if (
            await RepositoryState.IsOperationInProgressAsync(
                context: this._context,
                operation: ToolNames.REBASE_ON_MAIN,
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(OPERATION_IN_PROGRESS);
        }

        string branch = await RepositoryState.CurrentBranchAsync(
            context: this._context,
            operation: ToolNames.REBASE_ON_MAIN,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(DETACHED);

        return CommitPreconditions.IsProtectedBranch(branch) ? throw new ToolFailedException(PROTECTED_BRANCH) : branch;
    }

    private async ValueTask FetchAsync(CancellationToken cancellationToken)
    {
        await this._context.RequireOriginAsync(cancellationToken);

        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.REBASE_ON_MAIN,
            arguments: FetchTool.Fetch,
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask CheckSameAsOriginAsync(string branch, CancellationToken cancellationToken)
    {
        string remoteBranch = GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: branch);

        if (
            !await GitRefs.ExistsAsync(
                git: this._context.CreateGit(),
                fullRef: remoteBranch,
                cancellationToken: cancellationToken
            )
        )
        {
            return;
        }

        string local = await this.ShaAsync(revision: GitRefName.HEADS + branch, cancellationToken: cancellationToken);
        string remote = await this.ShaAsync(revision: remoteBranch, cancellationToken: cancellationToken);

        if (!StringComparer.Ordinal.Equals(x: local, y: remote))
        {
            throw new ToolFailedException(DIFFERS_FROM_ORIGIN);
        }
    }

    // origin/main's sha, so the rebase is onto exactly the commit that was checked
    private async ValueTask<string> OriginMainAsync(CancellationToken cancellationToken)
    {
        string main = GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: MainBranch.NAME);

        return await GitRefs.ExistsAsync(
            git: this._context.CreateGit(),
            fullRef: main,
            cancellationToken: cancellationToken
        )
            ? await this.ShaAsync(revision: main, cancellationToken: cancellationToken)
            : throw new ToolFailedException(NO_ORIGIN_MAIN);
    }

    private ValueTask<string> ShaAsync(string revision, CancellationToken cancellationToken)
    {
        return BranchSwitch.ShaAsync(
            context: this._context,
            operation: ToolNames.REBASE_ON_MAIN,
            revision: revision,
            cancellationToken: cancellationToken
        );
    }

    private static string UpToDate(string branch, string head)
    {
        return RebaseSteps.Serialize(
            new RebaseResponse(
                Status: RebaseSteps.UP_TO_DATE,
                Branch: branch,
                Head: head,
                PushNeedsLease: null,
                ConflictedFiles: null,
                Truncated: null,
                FullListFile: null,
                Step: null,
                Total: null,
                ExitCode: null,
                OutputFile: null
            )
        );
    }
}
