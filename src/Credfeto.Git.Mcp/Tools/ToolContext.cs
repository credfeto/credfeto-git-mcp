using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Git.Exceptions;
using Credfeto.Git.Mcp.Output;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// What every tool shares: git on the configured repository and the folder for large output. A failure reaches the
// client as fixed text; git's own error output goes to a file in the session folder, and only its path is returned
public sealed class ToolContext
{
    public const string ORIGIN = "origin";
    public const string NO_ORIGIN = "This repository has no origin remote";

    public static readonly TimeSpan LocalTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);

    private static readonly string[] Remotes = ["remote"];

    private readonly string? _git;

    public ToolContext(string repositoryRoot, string? git, OutputFolder output, TimeSpan commitTimeout)
    {
        this.RepositoryRoot = repositoryRoot;
        this._git = git;
        this.Output = output;
        this.CommitTimeout = commitTimeout;
    }

    public string RepositoryRoot { get; }

    public OutputFolder Output { get; }

    // How long commit and amend_message may run the hooks before git is stopped
    public TimeSpan CommitTimeout { get; }

    public GitRunner CreateGit()
    {
        return this._git is null
            ? throw new ToolFailedException("git was not found on PATH")
            : new(git: this._git, repositoryRoot: this.RepositoryRoot);
    }

    public ValueTask<GitResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        return GuardAsync(() =>
            this.CreateGit().RunAsync(arguments: arguments, timeout: timeout, cancellationToken: cancellationToken)
        );
    }

    // A timeout is returned as a result marked TimedOut, with git's output so far, rather than as a tool failure
    public ValueTask<GitResult> RunUntilTimeoutAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        return GuardAsync(() =>
            this.CreateGit()
                .RunUntilTimeoutAsync(arguments: arguments, timeout: timeout, cancellationToken: cancellationToken)
        );
    }

    // Reports a missing git or a timeout as a tool failure
    private static async ValueTask<GitResult> GuardAsync(Func<ValueTask<GitResult>> run)
    {
        try
        {
            return await run();
        }
        catch (Exception exception) when (exception is GitUnavailableException or GitTimeoutException)
        {
            throw new ToolFailedException(message: exception.Message, innerException: exception);
        }
    }

    // git's output, or a ToolFailedException when git fails
    public async ValueTask<string> RunCheckedAsync(
        string operation,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this.RunAsync(
            arguments: arguments,
            timeout: timeout,
            cancellationToken: cancellationToken
        );

        return result.Succeeded
            ? result.Output
            : throw await this.FailureAsync(operation: operation, result: result, cancellationToken: cancellationToken);
    }

    // git's output, null when git exits 1 (for the commands where that is an answer, such as a key or ref that is not
    // there), or a ToolFailedException for any other failure
    public async ValueTask<string?> RunOrNoneAsync(
        string operation,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this.RunAsync(
            arguments: arguments,
            timeout: timeout,
            cancellationToken: cancellationToken
        );

        return result.ExitCode switch
        {
            0 => result.Output,
            1 => null,
            _ => throw await this.FailureAsync(
                operation: operation,
                result: result,
                cancellationToken: cancellationToken
            ),
        };
    }

    // Streams git's output to a file in the session folder and returns the file's path
    public ValueTask<string> RunToFileCheckedAsync(
        string operation,
        IReadOnlyList<string> arguments,
        string fileName,
        CancellationToken cancellationToken
    )
    {
        return this.Output.WriteAsync(
            fileName: fileName,
            write: (temporary, token) => this.RunToTemporaryFileAsync(operation, arguments, temporary, token),
            cancellationToken: cancellationToken
        );
    }

    // A failure throws before the file is moved into place, so the last good output is kept
    private async ValueTask RunToTemporaryFileAsync(
        string operation,
        IReadOnlyList<string> arguments,
        string temporary,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this.RunToFileAsync(
            arguments: arguments,
            outputFile: temporary,
            cancellationToken: cancellationToken
        );

        if (!result.Succeeded)
        {
            throw await this.FailureAsync(operation: operation, result: result, cancellationToken: cancellationToken);
        }
    }

    private ValueTask<GitResult> RunToFileAsync(
        IReadOnlyList<string> arguments,
        string outputFile,
        CancellationToken cancellationToken
    )
    {
        return GuardAsync(() =>
            this.CreateGit()
                .RunToFileAsync(
                    arguments: arguments,
                    outputFile: outputFile,
                    timeout: LocalTimeout,
                    cancellationToken: cancellationToken
                )
        );
    }

    // The tools that talk to a remote only ever use origin, so a repository without one is refused up front
    public async ValueTask RequireOriginAsync(CancellationToken cancellationToken)
    {
        string remotes = await this.RunCheckedAsync(
            operation: "remote",
            arguments: Remotes,
            timeout: LocalTimeout,
            cancellationToken: cancellationToken
        );

        if (!remotes.Split('\n').Contains(value: ORIGIN, comparer: StringComparer.Ordinal))
        {
            throw new ToolFailedException(NO_ORIGIN);
        }
    }

    public async ValueTask<ToolFailedException> FailureAsync(
        string operation,
        GitResult result,
        CancellationToken cancellationToken
    )
    {
        string errorFile = await this.Output.WriteTextAsync(
            fileName: operation + "-error.txt",
            content: result.Error,
            cancellationToken: cancellationToken
        );

        return new(
            "git "
                + operation
                + " failed with exit code "
                + result.ExitCode.ToString(CultureInfo.InvariantCulture)
                + "; git's error output is in "
                + errorFile
        );
    }
}
