using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// Continues a rebase that stopped, once its conflicts are resolved and staged, keeping each commit's message
public sealed class RebaseContinueTool : GitTool
{
    public const string UNMERGED = "The index has unmerged entries; resolve and stage them before continuing";

    private static readonly string[] Unmerged = ["ls-files", "--unmerged", "-z"];
    private static readonly string[] Continue = ["rebase", "--continue"];

    private readonly ToolContext _context;

    public RebaseContinueTool(ToolContext context)
        : base(
            name: ToolNames.REBASE_CONTINUE,
            title: "Git rebase continue",
            description: "Continues the rebase in progress once its conflicts are resolved and staged, keeping each commit's message and running the repository's hooks. "
                + "Refuses when no rebase is in progress, or when the index still has unmerged entries. "
                + "Returns rebased with the new HEAD and whether a push needs force_with_lease, "
                + "or conflict with the unmerged files, the step it stopped at and replaying (the sha of the original commit being applied, also readable as the REBASE_HEAD ref). There are no parameters",
            schema: [],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: false, Idempotent: false)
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
            operation: ToolNames.REBASE_CONTINUE,
            cancellationToken: cancellationToken
        );

        string unmerged = await this._context.RunCheckedAsync(
            operation: ToolNames.REBASE_CONTINUE,
            arguments: Unmerged,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        if (unmerged.Length != 0)
        {
            throw new ToolFailedException(UNMERGED);
        }

        return await RebaseSteps.RunAsync(
            context: this._context,
            operation: ToolNames.REBASE_CONTINUE,
            branch: rebase.Branch,
            arguments: Continue,
            cancellationToken: cancellationToken
        );
    }
}
