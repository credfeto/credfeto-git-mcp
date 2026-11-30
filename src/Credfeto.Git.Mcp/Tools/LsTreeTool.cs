using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Tree;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class LsTreeTool : GitTool
{
    public const string FULL_LIST_FILE = "ls_tree.txt";

    private static readonly SchemaProperty Ref = new(Name: "ref", Description: ToolDescriptions.REF, Required: true);

    private static readonly SchemaProperty Folder = new(
        Name: "path",
        Description: "A folder relative to the repository root, as it is at the ref. Defaults to the root",
        Required: false
    )
    {
        DefaultValue = RepositoryPath.ROOT,
    };

    private readonly ToolContext _context;

    public LsTreeTool(ToolContext context)
        : base(
            name: ToolNames.LS_TREE,
            title: "Git ls-tree",
            description: "The entries directly in a folder at a ref (not recursive): each path with its mode and type (blob for a file or symlink, tree for a folder, commit for a submodule). No file content is returned. Lists at most 200 entries"
                + ToolDescriptions.FULL_LIST,
            schema: [Ref, Folder],
            hints: ToolHints.LocalReadOnly
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string folder = RepositoryPath.ResolveAtRef(
            repositoryRoot: this._context.RepositoryRoot,
            path: arguments.GetText(Folder)
        );
        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: arguments.GetText(Ref),
            cancellationToken: cancellationToken
        );
        await this.RequireFolderAsync(commit: commit, folder: folder, cancellationToken: cancellationToken);

        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.LS_TREE,
            arguments: ["ls-tree", "-z", Revisions.ObjectName(commit: commit, path: folder)],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<TreeEntry> entries = LsTreeParser.Parse(output: output, folder: folder);
        LsTreeResponse response = new(
            Sha: commit,
            Path: folder,
            EntryCount: entries.Count,
            Entries: CappedList.Inline(entries),
            Truncated: CappedList.IsTruncated(entries),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: entries,
                fileName: FULL_LIST_FILE,
                line: static entry => entry.Mode + " " + entry.Type + " " + entry.Path,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.LsTreeResponse);
    }

    private async ValueTask RequireFolderAsync(string commit, string folder, CancellationToken cancellationToken)
    {
        string type = await Revisions.ObjectTypeAsync(
            context: this._context,
            commit: commit,
            path: folder,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(Revisions.PATH_MISSING);

        if (!StringComparer.Ordinal.Equals(x: type, y: "tree"))
        {
            throw new ToolFailedException("The path is not a folder at the ref");
        }
    }
}
