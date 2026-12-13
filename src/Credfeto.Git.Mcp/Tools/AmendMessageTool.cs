using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tools;

public sealed class AmendMessageTool : HookedCommitTool
{
    // only with no paths and nothing staged: the new commit has HEAD's tree, so only the message changes
    private static readonly string[] Amend = ["commit", "--amend", "--only", "-S", "--cleanup=verbatim", "-F"];

    public AmendMessageTool(ToolContext context)
        : this(context: context, progressInterval: DefaultProgressInterval) { }

    public AmendMessageTool(ToolContext context, TimeSpan progressInterval)
        : base(
            context: context,
            name: ToolNames.AMEND_MESSAGE,
            title: "Git amend message",
            description: "Replaces the message of HEAD, exactly as given, keeping its changes; the new commit is signed with the configured key. The repository's hooks always run; the call must carry a progress token, and progress is sent while the hooks run, for up to the server's commit timeout (3 hours unless set lower). Refused when HEAD is on any remote-tracking ref (it has been pushed), when anything is staged, on main, master, develop or release/* or a detached HEAD, during a rebase or merge or with unmerged entries, or when user.name, user.email or user.signingkey is not configured. Returns the new sha and the commit's files (at most 200"
                + ToolDescriptions.FULL_LIST
                + "). When git or a hook refuses, HEAD is left as it was, and committed is false with git's exit code and the path of a file holding the hook and git output. When the hooks run past the timeout, git is stopped, HEAD is left as it was, and committed is false with timedOut true, elapsedSeconds and the path of a file holding the output so far. Either way, hookChangedFiles lists the tracked files that gained unstaged changes during the run",
            progressInterval: progressInterval
        ) { }

    protected override ValueTask CheckAsync(CancellationToken cancellationToken)
    {
        return CommitPreconditions.CheckAmendAsync(context: this.Context, cancellationToken: cancellationToken);
    }

    protected override IReadOnlyList<string> CommitArguments(string messageFile)
    {
        return [.. Amend, messageFile];
    }
}
