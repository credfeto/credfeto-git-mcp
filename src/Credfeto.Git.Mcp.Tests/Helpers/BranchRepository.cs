using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tools;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// Set-up and checks the branch tool tests share
internal static class BranchRepository
{
    // The checked-out branch, or HEAD when it is detached
    public static async ValueTask<string> CurrentBranchAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        string output = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["rev-parse", "--abbrev-ref", "HEAD"],
            cancellationToken: cancellationToken
        );

        return output.Trim();
    }

    // Whether the repository at the path (a work tree or a bare repository) has the fully qualified ref
    public static async ValueTask<bool> HasRefAsync(string path, string fullRef, CancellationToken cancellationToken)
    {
        string output = await TestGit.RunAsync(
            repository: path,
            arguments: ["for-each-ref", "--format=%(refname)", fullRef],
            cancellationToken: cancellationToken
        );

        return StringComparer.Ordinal.Equals(x: output.Trim(), y: fullRef);
    }

    // A commit of one file on the checked-out branch; returns its sha
    public static async ValueTask<string> CommitAsync(
        TestRepository repository,
        string name,
        string content,
        CancellationToken cancellationToken
    )
    {
        await repository.WriteAsync(relative: name, content: content, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: name, cancellationToken: cancellationToken);

        return await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
    }

    // A branch with one commit of its own made in another clone and pushed to origin, so this repository does not have
    // the commit until it fetches; returns the commit's sha
    public static async ValueTask<string> PushFromOtherCloneAsync(
        TestRepository repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        string other = await repository.CloneOriginAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["switch", "--quiet", "-C", branch],
            cancellationToken: cancellationToken
        );
        await File.WriteAllTextAsync(
            path: Path.Combine(path1: other, path2: "other.txt"),
            contents: "other\n",
            cancellationToken: cancellationToken
        );
        await TestGit.CommitAllAsync(repository: other, message: "other", cancellationToken: cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["push", "--quiet", "origin", branch],
            cancellationToken: cancellationToken
        );

        string sha = await TestGit.RunAsync(
            repository: other,
            arguments: ["rev-parse", "HEAD"],
            cancellationToken: cancellationToken
        );

        return sha.Trim();
    }

    // A context whose git fails any command that mentions checkout, so a tool that works with it never runs one
    public static ValueTask<ToolContext> WithoutCheckoutAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        return repository.ContextWithGitFailingOnAsync(pattern: "*checkout*", cancellationToken: cancellationToken);
    }
}
