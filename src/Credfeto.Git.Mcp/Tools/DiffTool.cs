using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Diff;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

public sealed class DiffTool : GitTool
{
    public const int MAXIMUM_PATHS = 50;
    public const int MAXIMUM_CONTEXT = 10;
    public const string REF_NEEDS_REF_BASE = "ref is only used when base is ref";
    public const string REF_BASE_NEEDS_REF = "base ref needs a ref to compare with";

    // No colour, and no external diff or textconv programs from the repository's configuration
    private static readonly string[] Common = ["diff", "--no-color", "--no-ext-diff", "--no-textconv"];
    private static readonly string[] Summary = ["--numstat", "-z"];
    private static readonly string[] Patch = ["--patch"];

    private static readonly SchemaProperty Base = new(
        Name: "base",
        Description: "What to compare: main (the commits on the current branch since it left main: the merge base of HEAD and origin/main, or the local main when there is no origin/main, to HEAD), staged (HEAD to the index), unstaged (the index to the work tree; untracked files are not included), head (HEAD to the work tree: staged and unstaged changes together; untracked files are not included) or ref (the merge base of ref and HEAD to HEAD)",
        Required: true
    )
    {
        Values = DiffBase.All,
    };

    private static readonly SchemaProperty Paths = new(
        Name: "paths",
        Description: "Only these paths (files or folders relative to the repository root), from 1 to 50 of them; any base",
        Required: false
    )
    {
        StringList = true,
        Minimum = 1,
        Maximum = MAXIMUM_PATHS,
    };

    private static readonly SchemaProperty Ref = new(
        Name: "ref",
        Description: ToolDescriptions.REF + ". Required when base is ref, and only used then",
        Required: false
    );

    private static readonly SchemaProperty Context = new(
        Name: "context",
        Description: "Lines of context around each change in the patch file, from 0 to 10 (git's default of 3 when left out)",
        Required: false
    )
    {
        WholeNumber = true,
        Minimum = 0,
        Maximum = MAXIMUM_CONTEXT,
    };

    private readonly ToolContext _context;

    public DiffTool(ToolContext context)
        : base(
            name: ToolNames.DIFF,
            title: "Git diff",
            description: "A summary of a diff (each file with its insertions and deletions, at most 200 files listed, and the totals) plus the path of a file holding the full patch. base picks what is compared, paths limits it to some files and context sets the lines of context in the patch; there is no option parameter",
            schema: [Base, Paths, Ref, Context],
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
        string baseName = arguments.GetChoice(Base);
        string? reference = arguments.GetText(Ref);
        IReadOnlyList<string>? paths = arguments.GetTextList(Paths);
        int? context = arguments.GetOptionalInteger(Context);

        IReadOnlyList<string> pathspec = this.ResolvePaths(baseName: baseName, paths: paths);
        DiffSelection selection = await this.SelectAsync(
            baseName: baseName,
            reference: reference,
            cancellationToken: cancellationToken
        );

        string numstat = await this._context.RunCheckedAsync(
            operation: ToolNames.DIFF,
            arguments: [.. Common, .. selection.Arguments, .. Summary, "--", .. pathspec],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<DiffFile> files = NumstatParser.Parse(numstat);
        string? diffFile =
            files.Count == 0
                ? null
                : await this._context.RunToFileCheckedAsync(
                    operation: ToolNames.DIFF,
                    arguments: [.. Common, .. selection.Arguments, .. Patch, .. Unified(context), "--", .. pathspec],
                    fileName: "diff-" + baseName + ".patch",
                    cancellationToken: cancellationToken
                );

        DiffResponse response = new(
            Base: baseName,
            Compares: selection.Compares,
            FileCount: files.Count,
            Insertions: files.Sum(static file => file.Insertions ?? 0),
            Deletions: files.Sum(static file => file.Deletions ?? 0),
            Files: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            DiffFile: diffFile,
            DiffBytes: diffFile is null ? 0 : new FileInfo(diffFile).Length
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.DiffResponse);
    }

    private static IReadOnlyList<string> Unified(int? context)
    {
        return context is { } lines ? ["--unified=" + lines.ToString(CultureInfo.InvariantCulture)] : [];
    }

    // The work tree and index bases name paths as they are on disk; main and ref name paths as they are in commits,
    // which need not exist in the work tree
    private IReadOnlyList<string> ResolvePaths(string baseName, IReadOnlyList<string>? paths)
    {
        if (paths is null)
        {
            return [];
        }

        bool inCommits =
            StringComparer.Ordinal.Equals(x: baseName, y: DiffBase.MAIN)
            || StringComparer.Ordinal.Equals(x: baseName, y: DiffBase.REF);

        return
        [
            .. paths.Select(path =>
                inCommits
                    ? RepositoryPath.ResolveAtRef(repositoryRoot: this._context.RepositoryRoot, path: path)
                    : RepositoryPath.Resolve(repositoryRoot: this._context.RepositoryRoot, path: path)
            ),
        ];
    }

    private ValueTask<DiffSelection> SelectAsync(
        string baseName,
        string? reference,
        CancellationToken cancellationToken
    )
    {
        bool refBase = StringComparer.Ordinal.Equals(x: baseName, y: DiffBase.REF);

        if (reference is not null && !refBase)
        {
            throw new ToolArgumentException(REF_NEEDS_REF_BASE);
        }

        return baseName switch
        {
            DiffBase.STAGED => ValueTask.FromResult(
                new DiffSelection(Arguments: ["--cached"], Compares: "HEAD to the index")
            ),
            DiffBase.UNSTAGED => ValueTask.FromResult(
                new DiffSelection(
                    Arguments: [],
                    Compares: "the index to the work tree (untracked files are not included)"
                )
            ),
            DiffBase.HEAD => ValueTask.FromResult(
                new DiffSelection(
                    Arguments: [RevisionSpec.HEAD],
                    Compares: "HEAD to the work tree (staged and unstaged; untracked files are not included)"
                )
            ),
            DiffBase.REF => this.SelectRefAsync(
                reference: reference ?? throw new ToolArgumentException(REF_BASE_NEEDS_REF),
                cancellationToken: cancellationToken
            ),
            _ => this.SelectMainAsync(cancellationToken),
        };
    }

    private async ValueTask<DiffSelection> SelectRefAsync(string reference, CancellationToken cancellationToken)
    {
        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: reference,
            cancellationToken: cancellationToken
        );

        return new(
            Arguments: ["--merge-base", commit, RevisionSpec.HEAD],
            Compares: "the merge base of HEAD and " + commit + " to HEAD"
        );
    }

    private async ValueTask<DiffSelection> SelectMainAsync(CancellationToken cancellationToken)
    {
        string main = await MainBranch.FindAsync(context: this._context, cancellationToken: cancellationToken);

        return new(
            Arguments: ["--merge-base", main, RevisionSpec.HEAD],
            Compares: "the merge base of HEAD and " + main + " to HEAD"
        );
    }
}
