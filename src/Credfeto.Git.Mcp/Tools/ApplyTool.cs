using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class ApplyTool : GitTool
{
    public const string NOT_TEXT =
        "The patch changes a binary file or could not be read; only text patches are applied";

    private const string BINARY_COUNT = "-";

    private static readonly string[] Numstat = ["apply", "--numstat", "-z"];
    private static readonly string[] Check = ["apply", "--check"];
    private static readonly string[] Apply = ["apply"];
    private static readonly string[] IndexOption = ["--index"];
    private static readonly string[] ReverseOption = ["--reverse"];
    private static readonly string[] NoOption = [];

    private static readonly SchemaProperty Patch = new(
        Name: "patch",
        Description: "The patch text, as git diff writes it. Every path it touches must be inside the repository and outside .git",
        Required: true
    );

    private static readonly SchemaProperty CheckOnly = new(
        Name: "check",
        Description: "Only check whether the patch applies, changing nothing",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty ToIndex = new(
        Name: "index",
        Description: "Apply the patch to the index as well as the work tree, so its changes are staged",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private readonly ToolContext _context;

    public ApplyTool(ToolContext context)
        : base(
            name: ToolNames.APPLY,
            title: "Git apply",
            description: "Applies a text patch to the work tree and, with index, the index; with check it only reports whether the patch applies (and git's reason when it does not, in a file whose path is returned). All or nothing: a patch that does not apply cleanly changes nothing. Binary patches, and patches touching a path outside the repository or inside .git, are refused. Returns the files the patch touches and each path whose state changed, with its state before and after"
                + ToolDescriptions.FULL_LIST,
            schema: [Patch, CheckOnly, ToIndex],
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
        // git cannot read the patch from its standard input here, so it goes to a file of its own for this call
        string patchFile = await this._context.Output.WriteTextAsync(
            fileName: ToolNames.APPLY
                + "-"
                + Guid.NewGuid().ToString(format: "N", provider: CultureInfo.InvariantCulture)
                + ".patch",
            content: arguments.GetText(Patch) ?? string.Empty,
            cancellationToken: cancellationToken
        );

        try
        {
            ApplyResponse response = await this.ApplyAsync(
                patchFile: patchFile,
                checkOnly: arguments.GetBoolean(CheckOnly),
                index: arguments.GetBoolean(ToIndex),
                cancellationToken: cancellationToken
            );

            return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.ApplyResponse);
        }
        finally
        {
            File.Delete(patchFile);
        }
    }

    private async ValueTask<ApplyResponse> ApplyAsync(
        string patchFile,
        bool checkOnly,
        bool index,
        CancellationToken cancellationToken
    )
    {
        // numstat names only the new path of each file, so the patch is also read in reverse to name the old paths:
        // the source of a rename and a deleted file
        IReadOnlyList<string> newPaths = await this.PatchPathsAsync(
            patchFile: patchFile,
            reverse: NoOption,
            cancellationToken: cancellationToken
        );
        IReadOnlyList<string> oldPaths = await this.PatchPathsAsync(
            patchFile: patchFile,
            reverse: ReverseOption,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> files = StagingPaths.ResolveAll(
            repositoryRoot: this._context.RepositoryRoot,
            paths: [.. newPaths.Union(second: oldPaths, comparer: StringComparer.Ordinal)]
        );

        string[] indexOption = index ? IndexOption : NoOption;

        if (checkOnly)
        {
            return await this.CheckAsync(
                patchFile: patchFile,
                index: index,
                indexOption: indexOption,
                files: files,
                cancellationToken: cancellationToken
            );
        }

        // git apply checks the whole patch before writing anything, so a patch that does not apply changes nothing
        StagingResponse result = await StagingChanges.RunAsync(
            context: this._context,
            operation: ToolNames.APPLY,
            arguments: [.. Apply, .. indexOption, patchFile],
            cancellationToken: cancellationToken
        );

        return new(CheckOnly: false, Index: index, Applies: true, Files: files, ErrorFile: null, Result: result);
    }

    private async ValueTask<ApplyResponse> CheckAsync(
        string patchFile,
        bool index,
        string[] indexOption,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this._context.RunAsync(
            arguments: [.. Check, .. indexOption, patchFile],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string? errorFile = result.Succeeded
            ? null
            : await this._context.Output.WriteTextAsync(
                fileName: ToolNames.APPLY + "-error.txt",
                content: result.Error,
                cancellationToken: cancellationToken
            );

        return new(
            CheckOnly: true,
            Index: index,
            Applies: result.Succeeded,
            Files: files,
            ErrorFile: errorFile,
            Result: null
        );
    }

    private async ValueTask<IReadOnlyList<string>> PatchPathsAsync(
        string patchFile,
        string[] reverse,
        CancellationToken cancellationToken
    )
    {
        string numstat = await this._context.RunCheckedAsync(
            operation: ToolNames.APPLY,
            arguments: [.. Numstat, .. reverse, patchFile],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return PatchPaths(numstat);
    }

    // Reads git apply --numstat -z, git's own reading of the patch: "<added>\t<deleted>\t<path>" for each file, with
    // "-" for the counts of a binary file
    private static IReadOnlyList<string> PatchPaths(string numstat)
    {
        return
        [
            .. numstat
                .Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries)
                .Select(static record => record.Split(separator: '\t', count: 3))
                .Select(static fields =>
                    fields.Length != 3
                    || fields[2].Length == 0
                    || StringComparer.Ordinal.Equals(x: fields[0], y: BINARY_COUNT)
                        ? throw new ToolFailedException(NOT_TEXT)
                        : fields[2]
                ),
        ];
    }
}
