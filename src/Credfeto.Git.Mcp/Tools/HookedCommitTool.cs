using System;
using System.Collections.Generic;
using System.Diagnostics;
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

// Runs git commit with the repository's hooks and signing, the message coming from a private file so it is never on a
// command line. Hooks can run builds and tests for minutes, so the call needs the client's progress token: progress
// is sent on an interval while git runs, which keeps the call alive past the client's own timeout
public abstract class HookedCommitTool : GitTool
{
    public const string PROGRESS_TOKEN_REQUIRED =
        "This tool runs the repository's hooks, which can take minutes, so the call must carry a progress token (_meta.progressToken) to receive progress notifications";

    public const string EMPTY_MESSAGE = "The commit message is empty";

    public static readonly TimeSpan DefaultProgressInterval = TimeSpan.FromSeconds(10);

    protected static readonly SchemaProperty Message = new(
        Name: "message",
        Description: "The whole commit message, used exactly as given: subject line, then a blank line and the body",
        Required: true
    );

    private static readonly string[] UnstagedNames = ["diff", "--name-only", "-z"];
    private static readonly string[] HeadSha = ["rev-parse", "--verify", "HEAD^{commit}"];

    private static readonly string[] HeadFiles =
    [
        "diff-tree",
        "--no-commit-id",
        "--name-only",
        "-r",
        "-z",
        "--root",
        "HEAD",
    ];

    private readonly string _operation;
    private readonly TimeSpan _progressInterval;

    protected HookedCommitTool(
        ToolContext context,
        string name,
        string title,
        string description,
        TimeSpan progressInterval
    )
        : base(
            name: name,
            title: title,
            description: description,
            schema: [Message],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: false, Idempotent: false)
        )
    {
        this.Context = context;
        this._operation = name;
        this._progressInterval = progressInterval;
    }

    protected ToolContext Context { get; }

    protected abstract ValueTask CheckAsync(CancellationToken cancellationToken);

    protected abstract IReadOnlyList<string> CommitArguments(string messageFile);

    // Reached only when the client gave no progress token
    protected sealed override ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        throw new ToolArgumentException(PROGRESS_TOKEN_REQUIRED);
    }

    protected sealed override ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        IToolProgress? progress,
        CancellationToken cancellationToken
    )
    {
        return progress is null
            ? this.ExecuteAsync(arguments: arguments, cancellationToken: cancellationToken)
            : this.CommitWithProgressAsync(
                arguments: arguments,
                progress: progress,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<string> CommitWithProgressAsync(
        ToolArguments arguments,
        IToolProgress progress,
        CancellationToken cancellationToken
    )
    {
        string message = arguments.GetText(Message) ?? string.Empty;

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ToolArgumentException(EMPTY_MESSAGE);
        }

        await this.CheckAsync(cancellationToken);

        string messageFile = await this.Context.Output.WriteTextAsync(
            fileName: this._operation
                + "-message-"
                + Guid.NewGuid().ToString(format: "N", provider: CultureInfo.InvariantCulture)
                + ".txt",
            content: message,
            cancellationToken: cancellationToken
        );

        try
        {
            CommitResponse response = await this.CommitAsync(
                messageFile: messageFile,
                progress: progress,
                cancellationToken: cancellationToken
            );

            return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.CommitResponse);
        }
        finally
        {
            File.Delete(messageFile);
        }
    }

    private async ValueTask<CommitResponse> CommitAsync(
        string messageFile,
        IToolProgress progress,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> unstagedBefore = await this.UnstagedAsync(cancellationToken);

        long started = Stopwatch.GetTimestamp();
        GitResult result = await this.RunWithProgressAsync(
            arguments: this.CommitArguments(messageFile),
            started: started,
            progress: progress,
            cancellationToken: cancellationToken
        );
        int elapsedSeconds = ElapsedSeconds(started);

        IReadOnlyList<string> unstagedAfter = await this.UnstagedAsync(cancellationToken);
        IReadOnlyList<string> hookChanged =
        [
            .. unstagedAfter.Except(second: unstagedBefore, comparer: StringComparer.Ordinal),
        ];

        return result.Succeeded
            ? await this.CommittedAsync(hookChanged: hookChanged, cancellationToken: cancellationToken)
            : await this.RefusedAsync(
                result: result,
                elapsedSeconds: elapsedSeconds,
                hookChanged: hookChanged,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<CommitResponse> CommittedAsync(
        IReadOnlyList<string> hookChanged,
        CancellationToken cancellationToken
    )
    {
        string sha = await this.Context.RunCheckedAsync(
            operation: this._operation,
            arguments: HeadSha,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        string names = await this.Context.RunCheckedAsync(
            operation: this._operation,
            arguments: HeadFiles,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> files = Split(names);

        return new(
            Committed: true,
            Sha: sha.TrimEnd('\n', '\r'),
            FileCount: files.Count,
            Files: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this.Context,
                entries: files,
                fileName: this._operation + ".txt",
                line: static path => path,
                cancellationToken: cancellationToken
            ),
            ExitCode: null,
            OutputFile: null,
            TimedOut: null,
            ElapsedSeconds: null,
            HookChangedFiles: hookChanged
        );
    }

    // git sends a hook's output to its own error output, so both streams together are what the hooks and git said; after
    // a timeout they are what was said before git was stopped, and there is no exit code from git to report
    private async ValueTask<CommitResponse> RefusedAsync(
        GitResult result,
        int elapsedSeconds,
        IReadOnlyList<string> hookChanged,
        CancellationToken cancellationToken
    )
    {
        string outputFile = await this.Context.Output.WriteTextAsync(
            fileName: this._operation + "-output.txt",
            content: result.Output + result.Error,
            cancellationToken: cancellationToken
        );

        return new(
            Committed: false,
            Sha: null,
            FileCount: null,
            Files: null,
            Truncated: null,
            FullListFile: null,
            ExitCode: result.TimedOut ? null : result.ExitCode,
            OutputFile: outputFile,
            TimedOut: result.TimedOut ? true : null,
            ElapsedSeconds: result.TimedOut ? elapsedSeconds : null,
            HookChangedFiles: hookChanged
        );
    }

    private async ValueTask<GitResult> RunWithProgressAsync(
        IReadOnlyList<string> arguments,
        long started,
        IToolProgress progress,
        CancellationToken cancellationToken
    )
    {
        await progress.ReportAsync(
            message: "git " + this._operation + " is running the hooks",
            cancellationToken: cancellationToken
        );

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<GitResult> run = this
            .Context.RunUntilTimeoutAsync(
                arguments: arguments,
                timeout: this.Context.CommitTimeout,
                cancellationToken: stop.Token
            )
            .AsTask();

        try
        {
            while (
                await Task.WhenAny(run, Task.Delay(delay: this._progressInterval, cancellationToken: stop.Token)) != run
            )
            {
                cancellationToken.ThrowIfCancellationRequested();

                await progress.ReportAsync(
                    message: "git "
                        + this._operation
                        + " is still running the hooks after "
                        + ElapsedSeconds(started).ToString(CultureInfo.InvariantCulture)
                        + " seconds",
                    cancellationToken: cancellationToken
                );
            }

            return await run;
        }
        finally
        {
            // A failed progress notification or a cancelled call must not leave git running on its own
            if (!run.IsCompleted)
            {
                await stop.CancelAsync();
                await ((Task)run).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async ValueTask<IReadOnlyList<string>> UnstagedAsync(CancellationToken cancellationToken)
    {
        string names = await this.Context.RunCheckedAsync(
            operation: this._operation,
            arguments: UnstagedNames,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return Split(names);
    }

    private static int ElapsedSeconds(long started)
    {
        return (int)Stopwatch.GetElapsedTime(started).TotalSeconds;
    }

    private static IReadOnlyList<string> Split(string names)
    {
        return names.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries);
    }
}
