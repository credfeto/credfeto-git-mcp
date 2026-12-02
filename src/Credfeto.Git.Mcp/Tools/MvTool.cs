using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class MvTool : GitTool
{
    public const string DESTINATION_EXISTS =
        "The destination already exists; mv never replaces a file or moves into an existing folder";

    private static readonly SchemaProperty From = new(
        Name: "from",
        Description: "The tracked file or folder to move, relative to the repository root",
        Required: true
    );

    private static readonly SchemaProperty To = new(
        Name: "to",
        Description: "The new path, relative to the repository root. Must not exist yet; its folder must",
        Required: true
    );

    private readonly ToolContext _context;

    public MvTool(ToolContext context)
        : base(
            name: ToolNames.MV,
            title: "Git mv",
            description: "Moves or renames a tracked file or folder, in the work tree and the index. Never replaces anything: a destination that already exists is refused. Returns each path whose state changed, with its state before and after. Lists at most 200 changes"
                + ToolDescriptions.FULL_LIST,
            schema: [From, To],
            hints: new(ReadOnly: false, OpenWorld: false, Idempotent: false)
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string from = StagingPaths.Resolve(repositoryRoot: this._context.RepositoryRoot, path: arguments.GetText(From));
        string to = StagingPaths.Resolve(repositoryRoot: this._context.RepositoryRoot, path: arguments.GetText(To));

        if (this.Exists(to))
        {
            throw new ToolFailedException(DESTINATION_EXISTS);
        }

        StagingResponse response = await StagingChanges.RunAsync(
            context: this._context,
            operation: ToolNames.MV,
            arguments: ["mv", "--", from, to],
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StagingResponse);
    }

    // git mv would move into an existing folder rather than refuse, so anything at all at the destination, a dangling
    // symlink included, is refused here first
    private bool Exists(string path)
    {
        string full = Path.Combine(path1: this._context.RepositoryRoot, path2: path);

        return File.Exists(full) || Directory.Exists(full) || new FileInfo(full).LinkTarget is not null;
    }
}
