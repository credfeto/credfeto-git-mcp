using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tools;

public sealed class CommitTool : HookedCommitTool
{
    // verbatim: the message is kept exactly as given, with no comment or whitespace stripping
    private static readonly string[] Commit = ["commit", "-S", "--cleanup=verbatim", "-F"];

    public CommitTool(ToolContext context)
        : this(context: context, progressInterval: DefaultProgressInterval) { }

    public CommitTool(ToolContext context, TimeSpan progressInterval)
        : base(
            context: context,
            name: ToolNames.COMMIT,
            title: "Git commit",
            description: "Commits what is staged, signed with the configured key, with the message exactly as given. The repository's hooks always run; the call must carry a progress token, and progress is sent while the hooks run, for up to the server's commit timeout (3 hours unless set lower). Refused when nothing is staged, on main, master, develop or release/* or a detached HEAD, during a rebase or merge or with unmerged entries, or when user.name, user.email or user.signingkey is not configured. Returns the new commit's sha and files (at most 200"
                + ToolDescriptions.FULL_LIST
                + "). When git or a hook refuses the commit, nothing is committed, the index is left as it was, and committed is false with git's exit code and the path of a file holding the hook and git output. When the hooks run past the timeout, git is stopped, nothing is committed, and committed is false with timedOut true, elapsedSeconds and the path of a file holding the output so far. Either way, hookChangedFiles lists the tracked files that gained unstaged changes during the run",
            progressInterval: progressInterval
        ) { }

    protected override ValueTask CheckAsync(CancellationToken cancellationToken)
    {
        return CommitPreconditions.CheckCommitAsync(context: this.Context, cancellationToken: cancellationToken);
    }

    protected override IReadOnlyList<string> CommitArguments(string messageFile)
    {
        return [.. Commit, messageFile];
    }
}
