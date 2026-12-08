using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

// Abandons a rebase in progress, putting the branch back where it was before the rebase started
public sealed class RebaseAbortTool : GitTool
{
    private static readonly string[] Abort = ["rebase", "--abort"];

    private readonly ToolContext _context;

    public RebaseAbortTool(ToolContext context)
        : base(
            name: ToolNames.REBASE_ABORT,
            title: "Git rebase abort",
            description: "Aborts the rebase in progress and puts the branch back where it was before the rebase started, discarding any conflict resolutions made so far. "
                + "Refuses when no rebase is in progress. Returns aborted with the branch and its restored HEAD. There are no parameters",
            schema: [],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: true, Idempotent: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        StatusOperation rebase = await RebaseSteps.RequireRebaseAsync(
            context: this._context,
            operation: ToolNames.REBASE_ABORT,
            cancellationToken: cancellationToken
        );

        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.REBASE_ABORT,
            arguments: Abort,
            timeout: RebaseSteps.RebaseTimeout,
            cancellationToken: cancellationToken
        );

        return RebaseSteps.Serialize(
            new RebaseResponse(
                Status: RebaseSteps.ABORTED,
                Branch: rebase.Branch,
                Head: await RebaseSteps.HeadAsync(
                    context: this._context,
                    operation: ToolNames.REBASE_ABORT,
                    cancellationToken: cancellationToken
                ),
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
