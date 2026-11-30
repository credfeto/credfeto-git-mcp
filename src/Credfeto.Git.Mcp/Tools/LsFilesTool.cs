using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class LsFilesTool : GitTool
{
    public const string FULL_LIST_FILE = "ls_files.txt";
    public const string TRACKED = "tracked";
    public const string UNTRACKED = "untracked";
    public const string IGNORED = "ignored";

    private static readonly string[] Tracked = ["ls-files", "-z", "--cached", "--"];
    private static readonly string[] Untracked = ["ls-files", "-z", "--others", "--exclude-standard", "--"];

    // An ignored folder is listed once, as the folder, rather than every file under it (such as bin/ or obj/)
    private static readonly string[] Ignored =
    [
        "ls-files",
        "-z",
        "--others",
        "--ignored",
        "--exclude-standard",
        "--directory",
        "--",
    ];

    private static readonly SchemaProperty Folder = new(
        Name: "path",
        Description: "A folder relative to the repository root to list under. Defaults to the root",
        Required: false
    )
    {
        DefaultValue = RepositoryPath.ROOT,
    };

    private static readonly SchemaProperty Ref = new(
        Name: "ref",
        Description: "List the files at this ref instead of the files in the index. " + ToolDescriptions.REF,
        Required: false
    );

    private static readonly SchemaProperty IncludeUntracked = new(
        Name: "untracked",
        Description: "Also list the untracked files that are not ignored. Not available with ref",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty IncludeIgnored = new(
        Name: "ignored",
        Description: "Also list the untracked files and folders that are ignored; an ignored folder is listed once, ending in /. Not available with ref",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private readonly ToolContext _context;

    public LsFilesTool(ToolContext context)
        : base(
            name: ToolNames.LS_FILES,
            title: "Git ls-files",
            description: "The tracked files under a folder, from the index or at a ref, with each name exactly as stored, optionally with the untracked and ignored files. Each entry has its path relative to the repository root and its state (tracked, untracked or ignored). Lists at most 200 files"
                + ToolDescriptions.FULL_LIST,
            schema: [Folder, Ref, IncludeUntracked, IncludeIgnored],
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
        string? revision = arguments.GetText(Ref);
        bool untracked = arguments.GetBoolean(IncludeUntracked);
        bool ignored = arguments.GetBoolean(IncludeIgnored);

        if (revision is not null && (untracked || ignored))
        {
            throw new ToolArgumentException("untracked and ignored cannot be used with ref");
        }

        (string? commit, string folder, IReadOnlyList<FileEntry> files) = revision is null
            ? await this.ListWorkTreeAsync(
                path: arguments.GetText(Folder),
                untracked: untracked,
                ignored: ignored,
                cancellationToken: cancellationToken
            )
            : await this.ListAtRefAsync(
                revision: revision,
                path: arguments.GetText(Folder),
                cancellationToken: cancellationToken
            );

        LsFilesResponse response = new(
            Sha: commit,
            Path: folder,
            FileCount: files.Count,
            Files: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: files,
                fileName: FULL_LIST_FILE,
                line: static file => file.State + " " + file.Path,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.LsFilesResponse);
    }

    private async ValueTask<(string? Commit, string Folder, IReadOnlyList<FileEntry> Files)> ListAtRefAsync(
        string revision,
        string? path,
        CancellationToken cancellationToken
    )
    {
        string folder = RepositoryPath.ResolveAtRef(repositoryRoot: this._context.RepositoryRoot, path: path);
        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: revision,
            cancellationToken: cancellationToken
        );
        List<FileEntry> files = [];
        await this.AddAsync(
            files: files,
            arguments: ["ls-tree", "-r", "-z", "--name-only", "--full-tree", commit, "--", folder],
            state: TRACKED,
            cancellationToken: cancellationToken
        );

        return (commit, folder, files);
    }

    private async ValueTask<(string? Commit, string Folder, IReadOnlyList<FileEntry> Files)> ListWorkTreeAsync(
        string? path,
        bool untracked,
        bool ignored,
        CancellationToken cancellationToken
    )
    {
        string folder = RepositoryPath.Resolve(repositoryRoot: this._context.RepositoryRoot, path: path);
        List<FileEntry> files = [];
        await this.AddAsync(
            files: files,
            arguments: [.. Tracked, folder],
            state: TRACKED,
            cancellationToken: cancellationToken
        );

        if (untracked)
        {
            await this.AddAsync(
                files: files,
                arguments: [.. Untracked, folder],
                state: UNTRACKED,
                cancellationToken: cancellationToken
            );
        }

        if (ignored)
        {
            await this.AddAsync(
                files: files,
                arguments: [.. Ignored, folder],
                state: IGNORED,
                cancellationToken: cancellationToken
            );
        }

        return (null, folder, files);
    }

    // -z: names are NUL-terminated and never quoted, so any file name comes back exactly
    private async ValueTask AddAsync(
        List<FileEntry> files,
        IReadOnlyList<string> arguments,
        string state,
        CancellationToken cancellationToken
    )
    {
        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.LS_FILES,
            arguments: arguments,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        foreach (string path in output.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries))
        {
            files.Add(new(Path: path, State: state));
        }
    }
}
