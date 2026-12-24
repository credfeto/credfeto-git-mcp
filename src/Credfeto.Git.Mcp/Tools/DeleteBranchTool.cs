using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Deletes a local branch once all of its commits are on a remote, with git branch -d so git's own merged check still
// applies. Only when allowRewrittenMerged is set and a check shows every change on the branch is already on origin/main
// (merged under rewritten shas by a rebase or squash) is git branch -D used. No remote branch is ever deleted
public sealed class DeleteBranchTool : GitTool
{
    public const string PROTECTED = "main, master, develop and release/* are never deleted";

    public const string NOT_FOUND = "There is no local branch with that name";

    public const string CHECKED_OUT =
        "The branch is checked out in a work tree; switch that work tree to another branch first";

    public const string UNPUSHED =
        "The branch has commits that are on no remote-tracking branch; push them first, or keep the branch";

    public const string NO_ORIGIN_MAIN =
        "The branch has commits that are on no remote-tracking branch, and there is no origin/main to compare it with; push them first, or keep the branch";

    public const string NOT_UPSTREAM =
        "The branch has changes that are not on origin/main; push them first, or keep the branch. The commits and paths that are not upstream are in ";

    public const string NOT_UPSTREAM_FILE = ToolNames.DELETE_BRANCH + "-not-upstream.txt";

    public const string CHERRY_CHECK = "cherry";

    public const string MERGE_TREE_CHECK = "merge-tree";

    private const string WORKTREE_BRANCH = "branch ";

    private const char CHERRY_NOT_UPSTREAM = '+';

    private const int MERGE_TREE_CONFLICTED = 1;

    private static readonly string[] FetchAll = ["fetch", "--quiet", "--all", "--prune", "--no-recurse-submodules"];
    private static readonly string[] WorktreeList = ["worktree", "list", "--porcelain"];

    private static readonly string OriginMain = GitRefName.RemoteBranch(
        remote: ToolContext.ORIGIN,
        branch: MainBranch.NAME
    );

    private static readonly SchemaProperty BranchName = new(
        Name: "name",
        Description: "The name of the local branch to delete, such as feat/42-add-tool (not origin/...)",
        Required: true
    );

    private static readonly SchemaProperty AllowRewrittenMerged = new(
        Name: "allowRewrittenMerged",
        Description: "Also delete a branch whose commits are on no remote when every change on it is already on origin/main under rewritten shas (rebase or squash merged), shown by git cherry or by merging it into origin/main changing nothing",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private readonly ToolContext _context;

    public DeleteBranchTool(ToolContext context)
        : base(
            name: ToolNames.DELETE_BRANCH,
            title: "Git delete branch",
            description: "Fetches every remote (pruning branches they no longer have), then deletes the local branch with git branch -d. "
                + "If fetching any remote fails, the branch is kept and the refusal has the fetch's exit code and a file with its error output. "
                + "Refuses main, master, develop and release/*, a branch checked out in any work tree, and a branch with commits that are on no remote-tracking branch; git itself refuses a branch that is not merged. "
                + "With allowRewrittenMerged, a branch with commits on no remote is deleted with git branch -D only when git cherry shows every commit already on origin/main, or merging it into origin/main changes nothing; mergeCheck in the answer names the check that passed. "
                + "When neither does, the refusal names a file listing the commits and paths that are not upstream. "
                + "Never deletes a remote branch. "
                + "A refusal has git's exit code and a file with its error output",
            schema: [BranchName, AllowRewrittenMerged],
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
        bool allowRewrittenMerged = arguments.GetBoolean(AllowRewrittenMerged);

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

        // Every check below is on this sha, so the branch is judged as it was when the checks started
        string sha = await BranchSwitch.ShaAsync(
            context: this._context,
            operation: ToolNames.DELETE_BRANCH,
            revision: fullRef,
            cancellationToken: cancellationToken
        );

        string? mergeCheck = await this.IsPushedAsync(sha: sha, cancellationToken: cancellationToken)
            ? null
            : await this.RequireRewrittenMergedAsync(
                sha: sha,
                allowRewrittenMerged: allowRewrittenMerged,
                cancellationToken: cancellationToken
            );

        _ = await this.RunAsync(
            arguments: ["branch", "--quiet", mergeCheck is null ? "-d" : "-D", branch],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        DeleteBranchResponse response = new(Branch: branch, Sha: sha, MergeCheck: mergeCheck);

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

    private async ValueTask<bool> IsPushedAsync(string sha, CancellationToken cancellationToken)
    {
        return await this.CountAsync(
                arguments: ["rev-list", "--count", sha, "--not", "--remotes"],
                cancellationToken: cancellationToken
            ) == 0;
    }

    private ValueTask<string> RequireRewrittenMergedAsync(
        string sha,
        bool allowRewrittenMerged,
        CancellationToken cancellationToken
    )
    {
        return allowRewrittenMerged
            ? this.RequireOnOriginMainAsync(sha: sha, cancellationToken: cancellationToken)
            : throw new ToolFailedException(UNPUSHED);
    }

    // The name of the check that shows every change on the branch is already on origin/main; when neither does, a
    // refusal naming a file with the commits and paths that are not upstream
    private async ValueTask<string> RequireOnOriginMainAsync(string sha, CancellationToken cancellationToken)
    {
        if (
            !await GitRefs.ExistsAsync(
                git: this._context.CreateGit(),
                fullRef: OriginMain,
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(NO_ORIGIN_MAIN);
        }

        IReadOnlyList<string> notUpstreamCommits = await this.CherryNotUpstreamAsync(
            sha: sha,
            cancellationToken: cancellationToken
        );

        if (
            notUpstreamCommits.Count == 0
            && !await this.HasMergeCommitsAsync(sha: sha, cancellationToken: cancellationToken)
        )
        {
            return CHERRY_CHECK;
        }

        IReadOnlyList<string> notUpstreamPaths = await this.MergeTreeNotUpstreamAsync(
            sha: sha,
            cancellationToken: cancellationToken
        );

        if (notUpstreamPaths.Count == 0)
        {
            return MERGE_TREE_CHECK;
        }

        string report = NotUpstreamReport(commits: notUpstreamCommits, paths: notUpstreamPaths);

        string file = await this._context.Output.WriteTextAsync(
            fileName: NOT_UPSTREAM_FILE,
            content: report,
            cancellationToken: cancellationToken
        );

        throw new ToolFailedException(NOT_UPSTREAM + file);
    }

    // git cherry compares each commit's patch, so a commit applied to origin/main under another sha is marked - and
    // one that is not is marked +
    private async ValueTask<IReadOnlyList<string>> CherryNotUpstreamAsync(
        string sha,
        CancellationToken cancellationToken
    )
    {
        string cherry = await this.RunAsync(
            arguments: ["cherry", "-v", OriginMain, sha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return
        [
            .. cherry
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(static line => line[0] == CHERRY_NOT_UPSTREAM)
                .Select(static line => line[1..].Trim()),
        ];
    }

    // A merge commit's own changes, such as a conflict resolution, are not compared by git cherry, so a branch with
    // one is left to the merge-tree check
    private async ValueTask<bool> HasMergeCommitsAsync(string sha, CancellationToken cancellationToken)
    {
        return await this.CountAsync(
                arguments: ["rev-list", "--count", "--merges", sha, "--not", OriginMain],
                cancellationToken: cancellationToken
            ) != 0;
    }

    // The paths a merge of the branch into origin/main would change or leave conflicted; none means every change on the
    // branch is already there
    private async ValueTask<IReadOnlyList<string>> MergeTreeNotUpstreamAsync(
        string sha,
        CancellationToken cancellationToken
    )
    {
        GitResult merge = await this._context.RunAsync(
            arguments: ["merge-tree", "--write-tree", "--name-only", "--no-messages", OriginMain, sha],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        // The merged tree's id comes first, then with a conflict the names of the conflicted paths
        string[] lines = merge.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        if (merge.Succeeded)
        {
            return await this.ChangedPathsAsync(mergedTree: lines[0], cancellationToken: cancellationToken);
        }

        // A conflict that names no path is never taken as nothing to merge
        return merge.ExitCode == MERGE_TREE_CONFLICTED && lines.Length > 1
            ? lines[1..]
            : throw await this._context.FailureAsync(
                operation: ToolNames.DELETE_BRANCH,
                result: merge,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<IReadOnlyList<string>> ChangedPathsAsync(
        string mergedTree,
        CancellationToken cancellationToken
    )
    {
        string changed = await this.RunAsync(
            arguments: ["diff", "--name-only", OriginMain + "^{tree}", mergedTree],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return changed.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string NotUpstreamReport(IReadOnlyList<string> commits, IReadOnlyList<string> paths)
    {
        StringBuilder report = new();
        _ = report.Append("Commits whose changes are not on origin/main (git cherry):\n");

        foreach (string commit in commits)
        {
            _ = report.Append(commit).Append('\n');
        }

        _ = report.Append("Paths a merge into origin/main would change or leave conflicted (git merge-tree):\n");

        foreach (string path in paths)
        {
            _ = report.Append(path).Append('\n');
        }

        return report.ToString();
    }

    private async ValueTask<int> CountAsync(string[] arguments, CancellationToken cancellationToken)
    {
        string count = await this.RunAsync(
            arguments: arguments,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return int.Parse(s: count.Trim(), provider: CultureInfo.InvariantCulture);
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
