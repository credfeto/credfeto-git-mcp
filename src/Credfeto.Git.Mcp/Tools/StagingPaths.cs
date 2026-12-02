using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// The paths the tools that change the index or work tree act on: each a checked work tree path, and never the whole
// repository at once, so one call cannot discard or remove everything
public static class StagingPaths
{
    public const string ROOT_REFUSED = "The repository root cannot be named here; name the files or folders instead";

    public static IReadOnlyList<string> ResolveAll(string repositoryRoot, IReadOnlyList<string> paths)
    {
        return [.. paths.Select(path => Resolve(repositoryRoot: repositoryRoot, path: path))];
    }

    public static string Resolve(string repositoryRoot, string? path)
    {
        string resolved = RepositoryPath.Resolve(repositoryRoot: repositoryRoot, path: path);

        return StringComparer.Ordinal.Equals(x: resolved, y: RepositoryPath.ROOT)
            ? throw new ToolArgumentException(ROOT_REFUSED)
            : resolved;
    }
}
