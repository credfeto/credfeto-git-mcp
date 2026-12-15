using System;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Deletes a local branch once all of its commits are on a remote. Only git branch -d is used, never -D, so git's own
// merged check still applies, and no remote branch is ever deleted
public sealed class DeleteBranchTool : GitTool
{
    public const string PROTECTED = "main, master, develop and release/* are never deleted";

    public const string NOT_FOUND = "There is no local branch with that name";

    public const string CHECKED_OUT =
        "The branch is checked out in a work tree; switch that work tree to another branch first";

    public const string UNPUSHED =
        "The branch has commits that are on no remote-tracking branch; push them first, or keep the branch";

    private const string WORKTREE_BRANCH = "branch ";

    private static readonly string[] FetchAll = ["fetch", "--quiet", "--all", "--prune", "--no-recurse-submodules"];
    private static readonly string[] WorktreeList = ["worktree", "list", "--porcelain"];

    private static readonly SchemaProperty BranchName = new(
        Name: "name",
        Description: "The name of the local branch to delete, such as feat/42-add-tool (not origin/...)",
        Required: true
    );

    private readonly ToolContext _context;

    public DeleteBranchTool(ToolContext context)
        : base(
            name: ToolNames.DELETE_BRANCH,
            title: "Git delete branch",
            description: "Fetches every remote (pruning branches they no longer have), then deletes the local branch with git branch -d. "
                + "If fetching any remote fails, the branch is kept and the refusal has the fetch's exit code and a file with its error output. "
                + "Refuses main, master, develop and release/*, a branch checked out in any work tree, and a branch with commits that are on no remote-tracking branch; git itself refuses a branch that is not merged. "
                + "Never force-deletes and never deletes a remote branch. "
                + "A refusal has git's exit code and a file with its error output. There is no option parameter",
            schema: [BranchName],
            hints: new(ReadOnly: false, OpenWorld: true, Destructive: true, Idempotent: false)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string branch = GitRefName.Validate(arguments.GetText(BranchName));

        if (CommitPreconditions.IsProtectedBranch(branch))
        {
            throw new ToolFailedException(PROTECTED);
        }

        string fullRef = GitRefName.Branch(branch);

        if (
            !await GitRefs.ExistsAsync(
                git: this._context.CreateGit(),
                fullRef: fullRef,
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(NOT_FOUND);
        }

        // So the remote-tracking branches the unpushed check compares against are as the remotes have them now
        _ = await this.RunAsync(
            arguments: FetchAll,
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        await this.RequireNotCheckedOutAsync(fullRef: fullRef, cancellationToken: cancellationToken);
        await this.RequirePushedAsync(fullRef: fullRef, cancellationToken: cancellationToken);

        string sha = await BranchSwitch.ShaAsync(
            context: this._context,
            operation: ToolNames.DELETE_BRANCH,
            revision: fullRef,
            cancellationToken: cancellationToken
        );

        _ = await this.RunAsync(
            arguments: ["branch", "--quiet", "-d", branch],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        DeleteBranchResponse response = new(Branch: branch, Sha: sha);

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.DeleteBranchResponse);
    }

    private async ValueTask RequireNotCheckedOutAsync(string fullRef, CancellationToken cancellationToken)
    {
        string worktrees = await this.RunAsync(
            arguments: WorktreeList,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string expected = WORKTREE_BRANCH + fullRef;

        foreach (ReadOnlySpan<char> line in worktrees.AsSpan().EnumerateLines())
        {
            if (line.SequenceEqual(expected))
            {
                throw new ToolFailedException(CHECKED_OUT);
            }
        }
    }

    private async ValueTask RequirePushedAsync(string fullRef, CancellationToken cancellationToken)
    {
        string count = await this.RunAsync(
            arguments: ["rev-list", "--count", fullRef, "--not", "--remotes"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        if (int.Parse(s: count.Trim(), provider: CultureInfo.InvariantCulture) != 0)
        {
            throw new ToolFailedException(UNPUSHED);
        }
    }

    private ValueTask<string> RunAsync(string[] arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        return this._context.RunCheckedAsync(
            operation: ToolNames.DELETE_BRANCH,
            arguments: arguments,
            timeout: timeout,
            cancellationToken: cancellationToken
        );
    }
}
