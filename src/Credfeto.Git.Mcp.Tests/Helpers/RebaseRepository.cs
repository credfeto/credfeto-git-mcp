using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tools;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// Set-up the rebase tool tests share: a feature branch off main, with main moved on at origin by another clone
internal static class RebaseRepository
{
    public const string BRANCH = "feature";

    // other.txt as the other clone commits it on main, so a feature commit of other.txt conflicts with it
    public const string CONFLICTING_FILE = "other.txt";

    // The feature branch with one commit for each file, in order; returns its sha
    public static async ValueTask<string> CreateFeatureAsync(
        TestRepository repository,
        IReadOnlyList<(string Name, string Content)> commits,
        CancellationToken cancellationToken
    )
    {
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);

        foreach ((string name, string content) in commits)
        {
            _ = await BranchRepository.CommitAsync(
                repository: repository,
                name: name,
                content: content,
                cancellationToken: cancellationToken
            );
        }

        return await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
    }

    // Main moved on at origin by one commit of other.txt; returns its sha
    public static ValueTask<string> MoveMainAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "main",
            cancellationToken: cancellationToken
        );
    }

    // A feature branch whose second of three commits conflicts with main as moved on at origin
    public static async ValueTask<TestRepository> CreateConflictingAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n"), (CONFLICTING_FILE, "feature\n"), ("b.txt", "b\n")],
            cancellationToken: cancellationToken
        );
        _ = await MoveMainAsync(repository: repository, cancellationToken: cancellationToken);

        return repository;
    }

    // A feature branch whose one commit adds every named file, while main as moved on at origin adds each of them with
    // other content, so the rebase stops with every file conflicting
    public static async ValueTask<TestRepository> CreateConflictingFilesAsync(
        IReadOnlyList<string> names,
        CancellationToken cancellationToken
    )
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string other = await repository.CloneOriginAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["switch", "--quiet", "-C", "main"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);

        foreach (string name in names)
        {
            await repository.WriteAsync(relative: name, content: "feature\n", cancellationToken: cancellationToken);
            await File.WriteAllTextAsync(
                path: Path.Combine(path1: other, path2: name),
                contents: "main\n",
                cancellationToken: cancellationToken
            );
        }

        await repository.CommitAllAsync(message: "feature", cancellationToken: cancellationToken);
        await TestGit.CommitAllAsync(repository: other, message: "main", cancellationToken: cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["push", "--quiet", "origin", "main"],
            cancellationToken: cancellationToken
        );

        return repository;
    }

    // Rebases the feature branch, which must stop at a conflict
    public static async ValueTask StartConflictAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RebaseOnMainTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        if (
            !StringComparer.Ordinal.Equals(
                x: answer.RootElement.GetProperty("status").GetString(),
                y: RebaseSteps.CONFLICT
            )
        )
        {
            throw new InvalidDataException("The rebase did not stop at a conflict: " + answer.RootElement);
        }
    }

    // A feature branch part way through merging main as moved on at origin, with nothing conflicting
    public static async ValueTask<TestRepository> StartMergeAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        _ = await MoveMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["fetch", "--quiet", "origin"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--no-ff", "--no-commit", "origin/main"],
            cancellationToken: cancellationToken
        );

        return repository;
    }

    // Resolves the conflicting file and stages it
    public static async ValueTask ResolveAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        await repository.WriteAsync(
            relative: CONFLICTING_FILE,
            content: "resolved\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["add", CONFLICTING_FILE], cancellationToken: cancellationToken);
    }

    public static bool IsRebaseInProgress(TestRepository repository)
    {
        return Directory.Exists(CommitRepository.GitPath(repository: repository, name: "rebase-merge"));
    }
}
