using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// Turns a caller's revision into the full sha of the commit it names, so every later git command gets a sha and
// never the caller's text
public static class Revisions
{
    public const string MISSING = "The ref does not name a commit in this repository";
    public const string PATH_MISSING = "The path does not exist at the ref";

    public static async ValueTask<string> ResolveCommitAsync(
        ToolContext context,
        string? revision,
        CancellationToken cancellationToken
    )
    {
        string valid = RevisionSpec.Validate(revision);
        GitResult result = await context.RunAsync(
            arguments: ["rev-parse", "--verify", "--quiet", valid + "^{commit}"],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        // --verify --quiet exits 1 with no output when the name does not resolve to a commit
        return result.ExitCode switch
        {
            0 => result.Output.Trim(),
            1 => throw new ToolFailedException(MISSING),
            _ => throw await context.FailureAsync(
                operation: "rev-parse",
                result: result,
                cancellationToken: cancellationToken
            ),
        };
    }

    // The type of the object at a path in a commit (blob, tree or commit), or null when nothing is there
    public static async ValueTask<string?> ObjectTypeAsync(
        ToolContext context,
        string commit,
        string path,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await context.RunAsync(
            arguments: ["cat-file", "-t", ObjectName(commit: commit, path: path)],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return result.Succeeded ? result.Output.Trim() : null;
    }

    // Throws unless the path exists in the commit as the expected object type (blob or tree)
    public static async ValueTask RequireObjectTypeAsync(
        ToolContext context,
        string commit,
        string path,
        string expectedType,
        string wrongTypeMessage,
        CancellationToken cancellationToken
    )
    {
        string type = await ObjectTypeAsync(
            context: context,
            commit: commit,
            path: path,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(PATH_MISSING);

        if (!StringComparer.Ordinal.Equals(x: type, y: expectedType))
        {
            throw new ToolFailedException(wrongTypeMessage);
        }
    }

    // <sha>:<path>, with "<sha>:" for the root tree
    public static string ObjectName(string commit, string path)
    {
        return StringComparer.Ordinal.Equals(x: path, y: RepositoryPath.ROOT) ? commit + ":" : commit + ":" + path;
    }
}
