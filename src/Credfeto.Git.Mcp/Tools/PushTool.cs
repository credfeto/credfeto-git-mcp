using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Pushes the checked-out branch to the branch of the same name on origin, with the repository's pre-push hook. Only a
// lease on origin's branch as last fetched can replace commits there; a plain force and every other refspec are never
// sent, and the protected branches are never pushed
public sealed class PushTool : GitTool
{
    public const string OUTPUT_FILE = "push-output.txt";

    public const string DETACHED = "HEAD is detached; switch to a branch before pushing";

    public const string PROTECTED_BRANCH =
        "main, master, develop, release/* and origin's default branch are not pushed; switch to a work branch";

    public const string OPERATION_IN_PROGRESS = "A rebase or merge is in progress; finish or abort it before pushing";

    public const string NO_REMOTE_BRANCH =
        "force_with_lease needs origin's branch as last fetched, and there is none; fetch first, or push without force_with_lease";

    // A pre-push hook can run a whole build and its tests before git sends anything
    public static readonly TimeSpan PushTimeout = TimeSpan.FromMinutes(30);

    private const string REMOTE_PREFIX = "remote: ";

    private static readonly SchemaProperty ForceWithLease = new(
        Name: "force_with_lease",
        Description: "Replace origin's branch even when the push is not a fast-forward, but only while origin's branch is still where it was when last fetched",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly string[] NoOption = [];
    private static readonly string[] SetUpstreamOption = ["--set-upstream"];

    private readonly ToolContext _context;

    public PushTool(ToolContext context)
        : base(
            name: ToolNames.PUSH,
            title: "Git push",
            description: "Pushes the current branch to the branch of the same name on origin, running the pre-push hook, and sets the upstream when the branch has none. "
                + "Refuses main, master, develop, release/* and origin's default branch, a detached HEAD, and a rebase or merge in progress. "
                + "force_with_lease replaces origin's branch only while it is still where it was when last fetched. "
                + "A rejected push is not retried: the answer has git's exit code and a file with its output. There is no remote, refspec or force parameter",
            schema: [ForceWithLease],
            hints: new(ReadOnly: false, OpenWorld: true, Destructive: true, Idempotent: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        bool forceWithLease = arguments.GetBoolean(ForceWithLease);
        string branch = await this.CheckBranchAsync(cancellationToken);

        string? oldSha = await this.OriginShaAsync(branch: branch, cancellationToken: cancellationToken);

        IReadOnlyList<string> lease = forceWithLease
            ? [await this.LeaseAsync(branch: branch, oldSha: oldSha, cancellationToken: cancellationToken)]
            : NoOption;

        string newSha = await this.LocalShaAsync(branch: branch, cancellationToken: cancellationToken);
        bool setUpstream = !await this.HasUpstreamAsync(branch: branch, cancellationToken: cancellationToken);

        GitResult result = await this._context.RunAsync(
            arguments:
            [
                "push",
                "--no-follow-tags",
                "--recurse-submodules=no",
                .. setUpstream ? SetUpstreamOption : NoOption,
                .. lease,
                ToolContext.ORIGIN,
                GitRefName.HEADS + branch + ":" + GitRefName.HEADS + branch,
            ],
            timeout: PushTimeout,
            cancellationToken: cancellationToken
        );

        // git sends the hooks' output and origin's messages to its own error output, so both streams together are
        // everything that was said
        string outputFile = await this._context.Output.WriteTextAsync(
            fileName: OUTPUT_FILE,
            content: result.Output + result.Error,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> remoteMessages = RemoteMessages(result.Error);
        PushResponse response = new(
            Pushed: result.Succeeded,
            Remote: ToolContext.ORIGIN,
            Branch: branch,
            OldSha: oldSha,
            NewSha: result.Succeeded ? newSha : null,
            UpstreamSet: result.Succeeded && setUpstream,
            ExitCode: result.Succeeded ? null : result.ExitCode,
            OutputFile: outputFile,
            RemoteMessages: CappedList.Inline(remoteMessages),
            RemoteMessagesTruncated: CappedList.IsTruncated(remoteMessages)
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.PushResponse);
    }

    // The branch's sha on origin now, or null when origin has no such branch; refuses origin's default branch
    private async ValueTask<string?> OriginShaAsync(string branch, CancellationToken cancellationToken)
    {
        await this._context.RequireOriginAsync(cancellationToken);

        string remoteRefs = await this._context.RunCheckedAsync(
            operation: ToolNames.PUSH,
            arguments: ["ls-remote", "--symref", ToolContext.ORIGIN, "HEAD", GitRefName.HEADS + branch],
            timeout: ToolContext.NetworkTimeout,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: LsRemoteParser.DefaultBranch(remoteRefs), y: branch))
        {
            throw new ToolFailedException(PROTECTED_BRANCH);
        }

        // ls-remote matches a pattern against the end of each ref, so refs/heads/x/refs/heads/<branch> would match too
        return LsRemoteParser
            .Parse(remoteRefs)
            .FirstOrDefault(entry => StringComparer.Ordinal.Equals(x: entry.Name, y: branch))
            ?.Sha;
    }

    private async ValueTask<string> CheckBranchAsync(CancellationToken cancellationToken)
    {
        string branch = await RepositoryState.CurrentBranchAsync(
            context: this._context,
            operation: ToolNames.PUSH,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(DETACHED);

        if (CommitPreconditions.IsProtectedBranch(branch))
        {
            throw new ToolFailedException(PROTECTED_BRANCH);
        }

        if (
            await RepositoryState.IsOperationInProgressAsync(
                context: this._context,
                operation: ToolNames.PUSH,
                cancellationToken: cancellationToken
            )
        )
        {
            throw new ToolFailedException(OPERATION_IN_PROGRESS);
        }

        return branch;
    }

    // The lease on origin's branch as last fetched, which is what origin must still have for the push to go through.
    // Refused when origin has no such branch now, or none was fetched
    private async ValueTask<string> LeaseAsync(string branch, string? oldSha, CancellationToken cancellationToken)
    {
        if (oldSha is null)
        {
            throw new ToolFailedException(NO_REMOTE_BRANCH);
        }

        string? sha = await this._context.RunOrNoneAsync(
            operation: ToolNames.PUSH,
            arguments:
            [
                "rev-parse",
                "--verify",
                "--quiet",
                GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: branch) + "^{commit}",
            ],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return sha is null
            ? throw new ToolFailedException(NO_REMOTE_BRANCH)
            : "--force-with-lease=" + GitRefName.HEADS + branch + ":" + sha.TrimEnd('\n', '\r');
    }

    private async ValueTask<string> LocalShaAsync(string branch, CancellationToken cancellationToken)
    {
        string sha = await this._context.RunCheckedAsync(
            operation: ToolNames.PUSH,
            arguments: ["rev-parse", "--verify", GitRefName.HEADS + branch + "^{commit}"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return sha.TrimEnd('\n', '\r');
    }

    private async ValueTask<bool> HasUpstreamAsync(string branch, CancellationToken cancellationToken)
    {
        string upstream = await this._context.RunCheckedAsync(
            operation: ToolNames.PUSH,
            arguments: ["for-each-ref", "--format=%(upstream)", GitRefName.HEADS + branch],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return !string.IsNullOrWhiteSpace(upstream);
    }

    // Lines origin sent back (such as a vulnerability notice), without git's "remote: " prefix or the padding it adds
    private static IReadOnlyList<string> RemoteMessages(string error)
    {
        return
        [
            .. error
                .Split('\n')
                .Where(static line => line.StartsWith(value: REMOTE_PREFIX, comparisonType: StringComparison.Ordinal))
                .Select(static line => line[REMOTE_PREFIX.Length..].TrimEnd()),
        ];
    }
}
