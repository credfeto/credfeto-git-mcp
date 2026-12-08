using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// Reads and changes a test repository's work tree and stash for the stash tool tests
internal static class StashRepository
{
    public static bool Exists(TestRepository repository, string relative)
    {
        return File.Exists(Path.Combine(path1: repository.Root, path2: relative));
    }

    public static Task<string> ReadAsync(
        TestRepository repository,
        string relative,
        CancellationToken cancellationToken
    )
    {
        return File.ReadAllTextAsync(
            path: Path.Combine(path1: repository.Root, path2: relative),
            cancellationToken: cancellationToken
        );
    }

    // Writes the content to README.md and stashes it with the message, so the new entry is stash@{0}
    public static async ValueTask StashAsync(
        TestRepository repository,
        string content,
        string message,
        CancellationToken cancellationToken
    )
    {
        await repository.WriteAsync(relative: "README.md", content: content, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["stash", "push", "--quiet", "--message=" + message],
            cancellationToken: cancellationToken
        );
    }

    // The messages of the stash's entries, newest first, as git lists them
    public static async ValueTask<string[]> SubjectsAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        string output = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["stash", "list", "--format=%gs"],
            cancellationToken: cancellationToken
        );

        return output.Split(separator: '\n', options: StringSplitOptions.RemoveEmptyEntries);
    }
}
