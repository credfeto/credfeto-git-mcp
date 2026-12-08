using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Status;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// What the rebase tools share: running a rebase command with the repository's hooks, and reading where it got to. A
// rebase that stops is left in progress, so the caller can resolve it and continue, or abort it
public static class RebaseSteps
{
    public const string UP_TO_DATE = "up_to_date";
    public const string REBASED = "rebased";
    public const string CONFLICT = "conflict";
    public const string ABORTED = "aborted";

    public const string NO_REBASE = "No rebase is in progress";

    // Hooks such as pre-rebase and post-rewrite can run a whole build
    public static readonly TimeSpan RebaseTimeout = TimeSpan.FromMinutes(30);

    private static readonly string[] Conflicted = ["diff", "--name-only", "--diff-filter=U", "-z"];

    // The rebase in progress; refuses when there is none, or when it is a merge instead
    public static async ValueTask<StatusOperation> RequireRebaseAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        StatusOperation? inProgress = await RepositoryState.OperationAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        return IsRebase(inProgress) ? inProgress : throw new ToolFailedException(NO_REBASE);
    }

    public static async ValueTask<IReadOnlyList<string>> ConflictedFilesAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string names = await context.RunCheckedAsync(
            operation: operation,
            arguments: Conflicted,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return names.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries);
    }

    // Runs the rebase command and reports where it got to: rebased when it finished, conflict when it stopped part way
    public static async ValueTask<string> RunAsync(
        ToolContext context,
        string operation,
        string? branch,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await context.RunAsync(
            arguments: arguments,
            timeout: RebaseTimeout,
            cancellationToken: cancellationToken
        );

        StatusOperation? stopped = await RepositoryState.OperationAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        if (IsRebase(stopped))
        {
            return Serialize(
                await StoppedAsync(
                    context: context,
                    operation: operation,
                    stopped: stopped,
                    result: result,
                    cancellationToken: cancellationToken
                )
            );
        }

        if (!result.Succeeded)
        {
            throw await context.FailureAsync(
                operation: operation,
                result: result,
                cancellationToken: cancellationToken
            );
        }

        return Serialize(
            new(
                Status: REBASED,
                Branch: branch,
                Head: await HeadAsync(context: context, operation: operation, cancellationToken: cancellationToken),
                PushNeedsLease: branch is not null
                    && await GitRefs.ExistsAsync(
                        git: context.CreateGit(),
                        fullRef: GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: branch),
                        cancellationToken: cancellationToken
                    ),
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

    public static ValueTask<string> HeadAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        return BranchSwitch.ShaAsync(
            context: context,
            operation: operation,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );
    }

    // A response that carries only where the branch is: up to date, or aborted
    public static string Plain(string status, string? branch, string head)
    {
        return Serialize(
            new(
                Status: status,
                Branch: branch,
                Head: head,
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

    public static string Serialize(RebaseResponse response)
    {
        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.RebaseResponse);
    }

    // git sends the hooks' output and its conflict messages to both streams, so both together are everything it said
    private static async ValueTask<RebaseResponse> StoppedAsync(
        ToolContext context,
        string operation,
        StatusOperation stopped,
        GitResult result,
        CancellationToken cancellationToken
    )
    {
        string outputFile = await context.Output.WriteTextAsync(
            fileName: operation + "-output.txt",
            content: result.Output + result.Error,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> files = await ConflictedFilesAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        return new(
            Status: CONFLICT,
            Branch: stopped.Branch,
            Head: await HeadAsync(context: context, operation: operation, cancellationToken: cancellationToken),
            PushNeedsLease: null,
            ConflictedFiles: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            FullListFile: await CappedList.WriteFullListAsync(
                context: context,
                entries: files,
                fileName: operation + "-conflicts.txt",
                line: static path => path,
                cancellationToken: cancellationToken
            ),
            Step: stopped.Step,
            Total: stopped.Total,
            ExitCode: result.ExitCode,
            OutputFile: outputFile
        );
    }

    private static bool IsRebase([NotNullWhen(true)] StatusOperation? operation)
    {
        return operation is not null && StringComparer.Ordinal.Equals(x: operation.Kind, y: OperationReader.REBASE);
    }
}
