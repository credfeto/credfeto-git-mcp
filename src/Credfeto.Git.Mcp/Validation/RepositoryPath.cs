using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Credfeto.Git.Mcp.Validation.Exceptions;

namespace Credfeto.Git.Mcp.Validation;

// A path a caller names, checked to be a plain file or folder inside the repository before it is passed to git
// (after --): never an option, never pathspec magic or a glob (except where a pattern is asked for), never outside the
// root or inside .git, and never reached through a symlinked folder
public static class RepositoryPath
{
    public const string ROOT = ".";

    private const string GIT_FOLDER = ".git";
    private const string PARENT = "..";
    private const string FORBIDDEN = "*?[\\";

    // A backslash would escape a glob character, so it stays refused even where globs are allowed
    private const string FORBIDDEN_IN_PATTERN = "\\";

    // The path relative to the repository root, with '/' separators ("." for the root itself)
    public static string Resolve(string repositoryRoot, string? path)
    {
        return Resolve(repositoryRoot: repositoryRoot, path: path, inWorkTree: true, forbidden: FORBIDDEN);
    }

    // The same checks for a path read at a ref, which need not exist in the work tree, so only the text is checked:
    // nothing on disk is looked at
    public static string ResolveAtRef(string repositoryRoot, string? path)
    {
        return Resolve(repositoryRoot: repositoryRoot, path: path, inWorkTree: false, forbidden: FORBIDDEN);
    }

    // A path that may hold the glob characters * ? and [ (git matches * across folders too), with every other check
    public static string ResolvePattern(string repositoryRoot, string? path)
    {
        return Resolve(repositoryRoot: repositoryRoot, path: path, inWorkTree: true, forbidden: FORBIDDEN_IN_PATTERN);
    }

    public static string ResolvePatternAtRef(string repositoryRoot, string? path)
    {
        return Resolve(repositoryRoot: repositoryRoot, path: path, inWorkTree: false, forbidden: FORBIDDEN_IN_PATTERN);
    }

    private static string Resolve(string repositoryRoot, string? path, bool inWorkTree, string forbidden)
    {
        if (!IsAcceptableText(path: path, forbidden: forbidden))
        {
            throw new InvalidRepositoryPathException();
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryRoot));
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path: path, basePath: root));
        string relative = Path.GetRelativePath(relativeTo: root, path: full);

        if (StringComparer.Ordinal.Equals(x: relative, y: ROOT))
        {
            return ROOT;
        }

        string[] parts = relative.Split(Path.DirectorySeparatorChar);

        // The leading character is checked again on the result, as "./-x" or "a/../:!x" only reach one through
        // normalising, and git reads pathspec magic even after --
        if (
            Path.IsPathRooted(relative)
            || !HasAcceptableStart(relative)
            || parts.Any(IsForbiddenComponent)
            || inWorkTree && HasSymlinkedFolder(root: root, parts: parts)
        )
        {
            throw new InvalidRepositoryPathException();
        }

        return string.Join(separator: '/', value: parts);
    }

    private static bool IsAcceptableText([NotNullWhen(true)] string? path, string forbidden)
    {
        return !string.IsNullOrWhiteSpace(path)
            && HasAcceptableStart(path)
            && !path.Any(character => IsForbiddenCharacter(character: character, forbidden: forbidden));
    }

    private static bool HasAcceptableStart(string path)
    {
        return path is not ['-' or ':', ..];
    }

    private static bool IsForbiddenCharacter(char character, string forbidden)
    {
        return character < ' ' || character == '\u007f' || forbidden.Contains(character, StringComparison.Ordinal);
    }

    private static bool IsForbiddenComponent(string component)
    {
        return StringComparer.Ordinal.Equals(x: component, y: PARENT)
            || StringComparer.OrdinalIgnoreCase.Equals(x: component, y: GIT_FOLDER);
    }

    // Every folder on the way to the last component must be a real folder: through a symlink the path could land
    // anywhere. The last component itself may be a symlink, as git tracks the link and not its target
    private static bool HasSymlinkedFolder(string root, string[] parts)
    {
        string current = root;

        foreach (string part in parts[..^1])
        {
            current = Path.Combine(path1: current, path2: part);

            // Read without following the link, so a dangling link counts too
            if (new FileInfo(current).LinkTarget is not null)
            {
                return true;
            }

            if (!Directory.Exists(current))
            {
                // Nothing further down exists yet, so nothing further down can be a link
                return false;
            }
        }

        return false;
    }
}
