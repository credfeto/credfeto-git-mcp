using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class RmTool : GitTool
{
    public const int MAXIMUM_PATHS = 200;

    private static readonly string[] CachedOption = ["--cached"];
    private static readonly string[] RecursiveOption = ["-r"];
    private static readonly string[] NoOption = [];

    private static readonly SchemaProperty Paths = new(
        Name: "paths",
        Description: "The tracked files or folders to remove, relative to the repository root (never the root itself)",
        Required: true
    )
    {
        StringList = true,
        Minimum = 1,
        Maximum = MAXIMUM_PATHS,
    };

    private static readonly SchemaProperty Cached = new(
        Name: "cached",
        Description: "Only remove the paths from the index, keeping the files in the work tree",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty Recursive = new(
        Name: "recursive",
        Description: "Allow a folder to be named, removing every tracked file under it",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private readonly ToolContext _context;

    public RmTool(ToolContext context)
        : base(
            name: ToolNames.RM,
            title: "Git rm",
            description: "Removes tracked files from the index and, unless cached, from the work tree. Never forced: git refuses to remove a file with changes that are not committed, so no work is lost. Returns each path whose state changed, with its state before and after. Lists at most 200 changes"
                + ToolDescriptions.FULL_LIST,
            schema: [Paths, Cached, Recursive],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: true, Idempotent: false)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> paths = StagingPaths.ResolveAll(
            repositoryRoot: this._context.RepositoryRoot,
            paths: arguments.GetTextList(Paths) ?? []
        );

        StagingResponse response = await StagingChanges.RunAsync(
            context: this._context,
            operation: ToolNames.RM,
            arguments:
            [
                "rm",
                .. arguments.GetBoolean(Cached) ? CachedOption : NoOption,
                .. arguments.GetBoolean(Recursive) ? RecursiveOption : NoOption,
                "--",
                .. paths,
            ],
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StagingResponse);
    }
}
