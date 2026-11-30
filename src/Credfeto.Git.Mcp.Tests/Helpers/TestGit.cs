using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// Drives git in a temporary repository, isolated from the user's hooks, signing and identity
public static class TestGit
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly string[] Isolation =
    [
        "-c",
        "user.name=Test",
        "-c",
        "user.email=test@example.com",
        "-c",
        "commit.gpgsign=false",
        "-c",
        "tag.gpgsign=false",
        "-c",
        "core.hooksPath=/dev/null",
        "-c",
        "init.defaultBranch=main",
    ];

    private static string? s_hermeticGit;

    public static string Executable { get; } =
        GitExecutable.FromProcess() ?? throw new InvalidOperationException("The tests need git on PATH");

    // A wrapper around the real git that ignores the host's global and system config and any identity set in the
    // environment, so commits always have the same author and committer whatever machine the tests run on
    public static async ValueTask<string> HermeticExecutableAsync(CancellationToken cancellationToken)
    {
        string? existing = Volatile.Read(ref s_hermeticGit);

        if (existing is not null)
        {
            return existing;
        }

        // Two callers racing here each write an identical wrapper, and either one is fine to keep
        string created = await CreateHermeticGitAsync(cancellationToken);

        return Interlocked.CompareExchange(location1: ref s_hermeticGit, value: created, comparand: null) ?? created;
    }

    private static async ValueTask<string> CreateHermeticGitAsync(CancellationToken cancellationToken)
    {
        string directory = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "git-mcp-tests-" + Guid.NewGuid().ToString("N")
        );
        _ = Directory.CreateDirectory(directory);

        string script = Path.Combine(path1: directory, path2: "git");
        await File.WriteAllTextAsync(
            path: script,
            contents: "#!/bin/sh\n"
                + "GIT_CONFIG_GLOBAL=/dev/null\nGIT_CONFIG_NOSYSTEM=1\n"
                + "GIT_AUTHOR_NAME=Test\nGIT_AUTHOR_EMAIL=test@example.com\n"
                + "GIT_COMMITTER_NAME=Test\nGIT_COMMITTER_EMAIL=test@example.com\n"
                + "export GIT_CONFIG_GLOBAL GIT_CONFIG_NOSYSTEM GIT_AUTHOR_NAME GIT_AUTHOR_EMAIL GIT_COMMITTER_NAME GIT_COMMITTER_EMAIL\n"
                + "exec '"
                + Executable
                + "' \"$@\"\n",
            cancellationToken: cancellationToken
        );

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path: script,
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }

        return script;
    }

    public static async ValueTask<string> RunAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await new GitRunner(
            git: await HermeticExecutableAsync(cancellationToken),
            repositoryRoot: repository
        ).RunAsync(arguments: [.. Isolation, .. arguments], timeout: Timeout, cancellationToken: cancellationToken);

        return result.Succeeded
            ? result.Output
            : throw new InvalidOperationException(
                "git " + string.Join(separator: ' ', values: arguments) + " failed: " + result.Error
            );
    }

    public static ValueTask InitAsync(string repository, CancellationToken cancellationToken)
    {
        return IgnoreAsync(
            RunAsync(repository: repository, arguments: ["init", "--quiet"], cancellationToken: cancellationToken)
        );
    }

    public static async ValueTask CommitAllAsync(string repository, string message, CancellationToken cancellationToken)
    {
        await IgnoreAsync(
            RunAsync(repository: repository, arguments: ["add", "--all"], cancellationToken: cancellationToken)
        );
        await IgnoreAsync(
            RunAsync(
                repository: repository,
                arguments: ["commit", "--quiet", "--no-verify", "-m", message],
                cancellationToken: cancellationToken
            )
        );
    }

    private static async ValueTask IgnoreAsync(ValueTask<string> run)
    {
        _ = await run;
    }
}
