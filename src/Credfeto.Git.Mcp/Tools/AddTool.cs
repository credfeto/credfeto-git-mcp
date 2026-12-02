using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class AddTool : GitTool
{
    public const int MAXIMUM_PATHS = 200;
    public const string PATHS_OR_ALL = "Give either paths or all, not both and not neither";
    public const string IGNORED = "One or more of the paths is ignored by git; ignored files are never added";

    private static readonly string[] AddAll = ["add", "--all"];
    private static readonly string[] AddPaths = ["add", "--"];
    private static readonly string[] CheckIgnore = ["check-ignore", "--"];

    private static readonly SchemaProperty Paths = new(
        Name: "paths",
        Description: "The files or folders to stage, relative to the repository root. Not with all",
        Required: false
    )
    {
        StringList = true,
        Minimum = 1,
        Maximum = MAXIMUM_PATHS,
    };

    private static readonly SchemaProperty All = new(
        Name: "all",
        Description: "Stage every change in the work tree: new, changed and deleted files. Not with paths",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private readonly ToolContext _context;

    public AddTool(ToolContext context)
        : base(
            name: ToolNames.ADD,
            title: "Git add",
            description: "Stages files in the index: either the paths given or, with all, every change in the work tree. Ignored files are never added; naming one refuses the whole call before anything is staged. Returns each path whose state changed, with its state before and after. Lists at most 200 changes"
                + ToolDescriptions.FULL_LIST,
            schema: [Paths, All],
            hints: new(ReadOnly: false, OpenWorld: false)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string>? paths = arguments.GetTextList(Paths);
        bool all = arguments.GetBoolean(All);

        bool hasPaths = paths is not null;

        if (all == hasPaths)
        {
            throw new ToolArgumentException(PATHS_OR_ALL);
        }

        IReadOnlyList<string> command = paths is null
            ? AddAll
            : await this.AddPathsAsync(paths: paths, cancellationToken: cancellationToken);

        StagingResponse response = await StagingChanges.RunAsync(
            context: this._context,
            operation: ToolNames.ADD,
            arguments: command,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StagingResponse);
    }

    private async ValueTask<IReadOnlyList<string>> AddPathsAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> resolved = StagingPaths.ResolveAll(
            repositoryRoot: this._context.RepositoryRoot,
            paths: paths
        );

        // check-ignore exits 1 when none of the paths is ignored; a tracked file is never reported, as git add stages
        // changes to it whatever the ignore rules say
        string? ignored = await this._context.RunOrNoneAsync(
            operation: ToolNames.ADD,
            arguments: [.. CheckIgnore, .. resolved],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return ignored is null ? [.. AddPaths, .. resolved] : throw new ToolFailedException(IGNORED);
    }
}
