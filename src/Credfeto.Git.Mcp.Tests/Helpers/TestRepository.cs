using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Configuration;
using Credfeto.Git.Mcp.Output;
using Credfeto.Git.Mcp.Tools;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// A temporary work tree (and, when asked for, a bare origin it was cloned from), plus a separate output folder
public sealed class TestRepository : IDisposable
{
    private readonly TemporaryDirectory _directory;
    private readonly string _git;

    private TestRepository(TemporaryDirectory directory, string git)
    {
        this._directory = directory;
        this._git = git;
        this.Root = directory.Combine("work");
        this.Origin = directory.Combine("origin.git");
        this.OutputDirectory = directory.Combine("output");
        this.Context = this.ContextWithCommitTimeout(GitMcpEnvironment.MaximumCommitTimeout);
    }

    public string Root { get; }

    public string Origin { get; }

    public string OutputDirectory { get; }

    public ToolContext Context { get; }

    public void Dispose()
    {
        this._directory.Dispose();
    }

    // A context on this repository whose commit and amend_message stop git once the hooks have run this long
    public ToolContext ContextWithCommitTimeout(TimeSpan commitTimeout)
    {
        return new(
            repositoryRoot: this.Root,
            git: this._git,
            output: new OutputFolder(this.OutputDirectory),
            commitTimeout: commitTimeout
        );
    }

    // An empty repository: main has no commits yet
    public static async ValueTask<TestRepository> CreateEmptyAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = new(
            directory: new TemporaryDirectory(),
            git: await TestGit.HermeticExecutableAsync(cancellationToken)
        );
        _ = Directory.CreateDirectory(repository.Root);
        await TestGit.InitAsync(repository: repository.Root, cancellationToken: cancellationToken);

        return repository;
    }

    // A repository with one commit on main holding README.md
    public static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await CreateEmptyAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "readme\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "first", cancellationToken: cancellationToken);

        return repository;
    }

    // A repository cloned from a bare origin that has one commit on main
    public static async ValueTask<TestRepository> CreateWithOriginAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await CreateAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: repository._directory.Path,
            arguments: ["clone", "--quiet", "--bare", repository.Root, repository.Origin],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["remote", "add", "origin", repository.Origin],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["fetch", "--quiet", "origin"], cancellationToken: cancellationToken);

        return repository;
    }

    public async ValueTask WriteAsync(string relative, string content, CancellationToken cancellationToken)
    {
        string path = Path.Combine(path1: this.Root, path2: relative);
        string? directory = Path.GetDirectoryName(path);

        if (directory is not null)
        {
            _ = Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(path: path, contents: content, cancellationToken: cancellationToken);
    }

    public ValueTask CommitAllAsync(string message, CancellationToken cancellationToken)
    {
        return TestGit.CommitAllAsync(repository: this.Root, message: message, cancellationToken: cancellationToken);
    }

    public async ValueTask GitAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        _ = await TestGit.RunAsync(repository: this.Root, arguments: arguments, cancellationToken: cancellationToken);
    }

    public async ValueTask<string> ShaAsync(string revision, CancellationToken cancellationToken)
    {
        string output = await TestGit.RunAsync(
            repository: this.Root,
            arguments: ["rev-parse", "--verify", revision],
            cancellationToken: cancellationToken
        );

        return output.Trim();
    }

    // A context on this repository whose git exits 2 when its arguments match the shell case pattern, and is the real
    // git otherwise: the only way to reach a failure that real git never gives once the earlier commands succeeded
    public ValueTask<ToolContext> ContextWithGitFailingOnAsync(string pattern, CancellationToken cancellationToken)
    {
        return this.ContextWithWrappedGitAsync(
            name: "failing-git",
            prelude: "case \"$*\" in\n  " + pattern + ") echo 'simulated failure' >&2; exit 2 ;;\nesac\n",
            cancellationToken: cancellationToken
        );
    }

    // A context on this repository whose git ignores the user's global and system config, so only the repository's
    // own settings are seen
    public ValueTask<ToolContext> ContextWithoutUserConfigAsync(CancellationToken cancellationToken)
    {
        return this.ContextWithWrappedGitAsync(
            name: "isolated-git",
            prelude: "GIT_CONFIG_GLOBAL=/dev/null\nGIT_CONFIG_NOSYSTEM=1\nexport GIT_CONFIG_GLOBAL GIT_CONFIG_NOSYSTEM\n",
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<ToolContext> ContextWithWrappedGitAsync(
        string name,
        string prelude,
        CancellationToken cancellationToken
    )
    {
        string script = this._directory.Combine(name);
        await File.WriteAllTextAsync(
            path: script,
            contents: "#!/bin/sh\n" + prelude + "exec '" + this._git + "' \"$@\"\n",
            cancellationToken: cancellationToken
        );

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path: script,
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }

        if (!OperatingSystem.IsWindows())
        {
            await WaitUntilExecutableAsync(script: script, cancellationToken: cancellationToken);
        }

        return new(
            repositoryRoot: this.Root,
            git: script,
            output: new OutputFolder(this._directory.Combine(name + "-output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );
    }

    // A script just written can be refused with "text file busy" while a process forked by a parallel test still holds
    // its write handle, so run it until it starts
    private static async ValueTask WaitUntilExecutableAsync(string script, CancellationToken cancellationToken)
    {
        const int attempts = 50;

        for (int attempt = 1; attempt < attempts; ++attempt)
        {
            try
            {
                await RunVersionAsync(script: script, cancellationToken: cancellationToken);

                return;
            }
            catch (Win32Exception)
            {
                await Task.Delay(delay: TimeSpan.FromMilliseconds(100), cancellationToken: cancellationToken);
            }
        }

        await RunVersionAsync(script: script, cancellationToken: cancellationToken);
    }

    private static async ValueTask RunVersionAsync(string script, CancellationToken cancellationToken)
    {
        using Process process = new()
        {
            StartInfo = new(script)
            {
                ArgumentList = { "--version" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
            },
        };
        process.Start();
        await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
    }

    // A second clone of origin, to change origin behind this repository's back
    public async ValueTask<string> CloneOriginAsync(CancellationToken cancellationToken)
    {
        string clone = this._directory.Combine("other");
        _ = await TestGit.RunAsync(
            repository: this._directory.Path,
            arguments: ["clone", "--quiet", this.Origin, clone],
            cancellationToken: cancellationToken
        );

        return clone;
    }
}
