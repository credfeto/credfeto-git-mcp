using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git.Exceptions;

namespace Credfeto.Git.Mcp.Git;

// Runs git on one repository: by absolute path, with -C <root>, no shell, stdin closed, and none of the variables that
// would point git at another repository
public sealed class GitRunner
{
    // Not an exit code git can give, so a stopped run is never mistaken for one that finished
    public const int TIMED_OUT_EXIT_CODE = -1;

    private const int READ_BUFFER_SIZE = 4096;

    // Variables git exports to hooks that point it at a specific repository; inherited by the child they would
    // override the -C directory
    private static readonly string[] RepositoryLocatingVariables =
    [
        "GIT_DIR",
        "GIT_WORK_TREE",
        "GIT_INDEX_FILE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_COMMON_DIR",
        "GIT_NAMESPACE",
        "GIT_PREFIX",
        "GIT_CEILING_DIRECTORIES",
        "GIT_DISCOVERY_ACROSS_FILESYSTEM",
    ];

    private readonly string _git;

    public GitRunner(string git, string repositoryRoot)
    {
        this._git = git;
        this.RepositoryRoot = repositoryRoot;
    }

    public string RepositoryRoot { get; }

    public ValueTask<GitResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        return this.RunCoreAsync(
            arguments: arguments,
            outputFile: null,
            timeout: timeout,
            returnOnTimeout: false,
            cancellationToken: cancellationToken
        );
    }

    // Streams git's stdout into a new file instead of memory, for output that may be large
    public ValueTask<GitResult> RunToFileAsync(
        IReadOnlyList<string> arguments,
        string outputFile,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        return this.RunCoreAsync(
            arguments: arguments,
            outputFile: outputFile,
            timeout: timeout,
            returnOnTimeout: false,
            cancellationToken: cancellationToken
        );
    }

    // Like RunAsync, but reaching the time limit stops git and returns what it wrote until then, marked TimedOut, rather
    // than throwing: for long hook runs, where that output is the only clue to what the hooks were doing
    public ValueTask<GitResult> RunUntilTimeoutAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        return this.RunCoreAsync(
            arguments: arguments,
            outputFile: null,
            timeout: timeout,
            returnOnTimeout: true,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<GitResult> RunCoreAsync(
        IReadOnlyList<string> arguments,
        string? outputFile,
        TimeSpan timeout,
        bool returnOnTimeout,
        CancellationToken cancellationToken
    )
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        using Process process = new() { StartInfo = this.CreateStartInfo(arguments) };

        Start(process);

        // Read as it arrives rather than all at once at the end, so what git wrote before a timeout is still there
        StringBuilder output = new();
        StringBuilder error = new();
        Task errorReader = ReadTextAsync(reader: process.StandardError, text: error, cancellationToken: limit.Token);

        try
        {
            await ReadOutputAsync(
                process: process,
                outputFile: outputFile,
                output: output,
                cancellationToken: limit.Token
            );
            await errorReader;
            await process.WaitForExitAsync(limit.Token);

            return new(ExitCode: process.ExitCode, Output: output.ToString(), Error: error.ToString());
        }
        catch (OperationCanceledException exception)
        {
            Kill(process);

            // The reader must have stopped before its text is read
            await errorReader.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return returnOnTimeout
                ? new(ExitCode: TIMED_OUT_EXIT_CODE, Output: output.ToString(), Error: error.ToString())
                {
                    TimedOut = true,
                }
                : throw new GitTimeoutException(
                    message: "git did not finish in time and was stopped",
                    innerException: exception
                );
        }
    }

    private static void Start(Process process)
    {
        try
        {
            if (!process.Start())
            {
                throw new GitUnavailableException();
            }
        }
        catch (Win32Exception exception)
        {
            throw new GitUnavailableException(message: "git could not be started", innerException: exception);
        }

        process.StandardInput.Close();
    }

    private static async ValueTask ReadOutputAsync(
        Process process,
        string? outputFile,
        StringBuilder output,
        CancellationToken cancellationToken
    )
    {
        if (outputFile is null)
        {
            await ReadTextAsync(reader: process.StandardOutput, text: output, cancellationToken: cancellationToken);

            return;
        }

        await using FileStream file = new(path: outputFile, options: PrivateFiles.NewFile());
        await process.StandardOutput.BaseStream.CopyToAsync(destination: file, cancellationToken: cancellationToken);
    }

    private static async Task ReadTextAsync(
        StreamReader reader,
        StringBuilder text,
        CancellationToken cancellationToken
    )
    {
        char[] buffer = new char[READ_BUFFER_SIZE];
        int read;

        while ((read = await reader.ReadAsync(buffer: buffer.AsMemory(), cancellationToken: cancellationToken)) > 0)
        {
            _ = text.Append(value: buffer, startIndex: 0, charCount: read);
        }
    }

    private ProcessStartInfo CreateStartInfo(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = this._git,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(this.RepositoryRoot);

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (string variable in RepositoryLocatingVariables)
        {
            _ = startInfo.Environment.Remove(variable);
        }

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        startInfo.Environment["GIT_PAGER"] = "cat";
        // stdin is closed, so no editor could ever be used: "true" keeps the message or rebase plan git prepared. Set in
        // the environment because an inherited GIT_EDITOR or GIT_SEQUENCE_EDITOR outranks the config settings
        startInfo.Environment["GIT_EDITOR"] = "true";
        startInfo.Environment["GIT_SEQUENCE_EDITOR"] = "true";
        // Untranslated messages for the parsers, but with a UTF-8 encoding: hooks inherit this, and LC_ALL=C turns off
        // Python's locale coercion, so tools such as ansible-lint then fail with no UTF-8 locale
        startInfo.Environment["LC_ALL"] = "C.UTF-8";

        return startInfo;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It already exited
        }
    }
}
