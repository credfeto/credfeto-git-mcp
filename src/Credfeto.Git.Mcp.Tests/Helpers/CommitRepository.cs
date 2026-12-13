using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// A repository ready for the commit tools: on a work branch, with a repository-local identity and an SSH signing key
// that git can both sign with and verify
internal static class CommitRepository
{
    public const string BRANCH = "feature";
    public const string EMAIL = "test@example.com";

    // A hook that says it has started and then runs far longer than ShortCommitTimeout
    public const string SLOW_HOOK_STARTED = "the slow hook started";
    public const string SLOW_HOOK = "echo '" + SLOW_HOOK_STARTED + "' >&2\nsleep 60\n";

    // Long enough for git to start the hook and the hook to write its line, short enough to keep the tests quick
    public static readonly TimeSpan ShortCommitTimeout = TimeSpan.FromSeconds(3);

    public static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);
        await ConfigureAsync(repository: repository, cancellationToken: cancellationToken);

        return repository;
    }

    // Identity and signing, with the key kept in the git folder so it goes when the repository does
    public static async ValueTask ConfigureAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        string key = GitPath(repository: repository, name: "signing-key");
        await RunAsync(
            file: "ssh-keygen",
            arguments: ["-q", "-t", "ed25519", "-N", "", "-C", EMAIL, "-f", key],
            input: null,
            cancellationToken: cancellationToken
        );

        string publicKey = await File.ReadAllTextAsync(path: key + ".pub", cancellationToken: cancellationToken);
        string allowedSigners = GitPath(repository: repository, name: "allowed-signers");
        await File.WriteAllTextAsync(
            path: allowedSigners,
            contents: EMAIL + " " + publicKey,
            cancellationToken: cancellationToken
        );

        // No background auto-maintenance: its detached git processes outlive the test and, under a PID 1 that never
        // reaps, pile up as zombies
        await SetAsync(
            repository: repository,
            key: "maintenance.auto",
            value: "false",
            cancellationToken: cancellationToken
        );
        await SetAsync(repository: repository, key: "user.name", value: "Test", cancellationToken: cancellationToken);
        await SetAsync(repository: repository, key: "user.email", value: EMAIL, cancellationToken: cancellationToken);
        await SetAsync(repository: repository, key: "gpg.format", value: "ssh", cancellationToken: cancellationToken);
        await SetAsync(
            repository: repository,
            key: "user.signingkey",
            value: key,
            cancellationToken: cancellationToken
        );
        await SetAsync(
            repository: repository,
            key: "gpg.ssh.allowedSignersFile",
            value: allowedSigners,
            cancellationToken: cancellationToken
        );
    }

    // A new file, staged
    public static async ValueTask StageAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "new.txt"], cancellationToken: cancellationToken);
    }

    // The script is written by a child process, so no write handle to it is ever open in this process for a process
    // forked by a parallel test to inherit, which would make running it fail with "text file busy"
    public static ValueTask WriteHookAsync(
        TestRepository repository,
        string name,
        string script,
        CancellationToken cancellationToken
    )
    {
        return WriteHookAsync(
            gitDirectory: GitPath(repository: repository, name: string.Empty),
            name: name,
            script: script,
            cancellationToken: cancellationToken
        );
    }

    // A hook in any git folder, such as a bare origin's
    public static ValueTask WriteHookAsync(
        string gitDirectory,
        string name,
        string script,
        CancellationToken cancellationToken
    )
    {
        return RunAsync(
            file: "/bin/sh",
            arguments:
            [
                "-c",
                "mkdir -p \"$(dirname \"$1\")\" && cat > \"$1\" && chmod 700 \"$1\"",
                "sh",
                Path.Combine(path1: gitDirectory, path2: "hooks", path3: name),
            ],
            input: "#!/bin/sh\n" + script,
            cancellationToken: cancellationToken
        );
    }

    // A JSON array of strings from an answer
    public static IReadOnlyList<string> Strings(JsonElement array)
    {
        return [.. array.EnumerateArray().Select(static item => item.GetString() ?? string.Empty)];
    }

    public static string GitPath(TestRepository repository, string name)
    {
        return Path.Combine(path1: repository.Root, path2: ".git", path3: name);
    }

    // The message of HEAD exactly as stored: everything after the headers
    public static async ValueTask<string> HeadMessageAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        string commit = await HeadObjectAsync(repository: repository, cancellationToken: cancellationToken);

        return commit[(commit.IndexOf(value: "\n\n", comparisonType: StringComparison.Ordinal) + 2)..];
    }

    public static ValueTask<string> HeadObjectAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["cat-file", "commit", "HEAD"],
            cancellationToken: cancellationToken
        );
    }

    // G when HEAD carries a good signature from the test key
    public static async ValueTask<string> HeadSignatureAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        string output = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["log", "-1", "--format=%G?", "HEAD"],
            cancellationToken: cancellationToken
        );

        return output.Trim();
    }

    // The answer for SLOW_HOOK stopped at ShortCommitTimeout: nothing committed, no exit code from git, and the hook's
    // output so far in the output file. The upper bound on elapsedSeconds shows git was stopped, not waited for
    public static async ValueTask AssertTimedOutAsync(JsonElement root, CancellationToken cancellationToken)
    {
        Assert.False(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.True(condition: root.GetProperty("timedOut").GetBoolean(), userMessage: root.ToString());
        Assert.InRange(
            actual: root.GetProperty("elapsedSeconds").GetInt32(),
            low: (int)ShortCommitTimeout.TotalSeconds,
            high: 30
        );
        Assert.False(
            condition: root.TryGetProperty(propertyName: "exitCode", value: out _),
            userMessage: "An exit code was given"
        );
        Assert.False(condition: root.TryGetProperty(propertyName: "sha", value: out _), userMessage: "A sha was given");
        string output = await File.ReadAllTextAsync(
            path: root.GetProperty("outputFile").GetString() ?? string.Empty,
            cancellationToken: cancellationToken
        );
        Assert.Contains(
            expectedSubstring: SLOW_HOOK_STARTED,
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask SetAsync(
        TestRepository repository,
        string key,
        string value,
        CancellationToken cancellationToken
    )
    {
        return repository.GitAsync(arguments: ["config", "--local", key, value], cancellationToken: cancellationToken);
    }

    private static async ValueTask RunAsync(
        string file,
        string[] arguments,
        string? input,
        CancellationToken cancellationToken
    )
    {
        using Process process = new()
        {
            StartInfo = new(file)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };

        foreach (string argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();

        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
        }

        process.StandardInput.Close();
        Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(file + " failed: " + await error);
        }
    }
}
