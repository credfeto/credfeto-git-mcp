using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class RestoreTool : GitTool
{
    public const int MAXIMUM_PATHS = 200;
    public const string STAGED_OR_WORKTREE = "Give staged, worktree or both";

    private static readonly string[] StagedOption = ["--staged"];
    private static readonly string[] WorkTreeOption = ["--worktree"];
    private static readonly string[] NoOption = [];

    private static readonly SchemaProperty Paths = new(
        Name: "paths",
        Description: "The files or folders to restore, relative to the repository root (never the root itself)",
        Required: true
    )
    {
        StringList = true,
        Minimum = 1,
        Maximum = MAXIMUM_PATHS,
    };

    private static readonly SchemaProperty Staged = new(
        Name: "staged",
        Description: "Restore the index: unstage the changes to the paths",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty WorkTree = new(
        Name: "worktree",
        Description: "Restore the work tree: discard the unstaged changes to the paths. These changes cannot be got back",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty Source = new(
        Name: "source",
        Description: "Restore the paths as they are at this ref instead of from the index (for worktree) or HEAD (for staged). "
            + ToolDescriptions.REF,
        Required: false
    );

    private readonly ToolContext _context;

    public RestoreTool(ToolContext context)
        : base(
            name: ToolNames.RESTORE,
            title: "Git restore",
            description: "Restores files in the index (staged), the work tree (worktree) or both, from the index, HEAD or a source ref. Discarding work tree changes cannot be undone. Returns each path whose state changed, with its state before and after. Lists at most 200 changes"
                + ToolDescriptions.FULL_LIST,
            schema: [Paths, Staged, WorkTree, Source],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: true)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        bool staged = arguments.GetBoolean(Staged);
        bool workTree = arguments.GetBoolean(WorkTree);

        if (!staged && !workTree)
        {
            throw new ToolArgumentException(STAGED_OR_WORKTREE);
        }

        IReadOnlyList<string> paths = StagingPaths.ResolveAll(
            repositoryRoot: this._context.RepositoryRoot,
            paths: arguments.GetTextList(Paths) ?? []
        );

        IReadOnlyList<string> source = await this.SourceAsync(
            revision: arguments.GetText(Source),
            cancellationToken: cancellationToken
        );

        StagingResponse response = await StagingChanges.RunAsync(
            context: this._context,
            operation: ToolNames.RESTORE,
            arguments:
            [
                "restore",
                .. staged ? StagedOption : NoOption,
                .. workTree ? WorkTreeOption : NoOption,
                .. source,
                "--",
                .. paths,
            ],
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StagingResponse);
    }

    // The ref is resolved to its commit first, so git is only ever given a checked sha
    private async ValueTask<IReadOnlyList<string>> SourceAsync(string? revision, CancellationToken cancellationToken)
    {
        if (revision is null)
        {
            return NoOption;
        }

        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: revision,
            cancellationToken: cancellationToken
        );

        return ["--source=" + commit];
    }
}
