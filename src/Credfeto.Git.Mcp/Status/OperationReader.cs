using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Status;

// Reads a rebase or merge in progress from the files git keeps in its folder. They are written by whoever can write to
// the repository, so each value is checked before it is returned: a missing, oversized or linked file, or text that is
// not the expected shape, gives null for that value
public static class OperationReader
{
    public const string REBASE = "rebase";
    public const string MERGE = "merge";

    private const int MAXIMUM_FILE_BYTES = 4096;
    private const int SHA1_LENGTH = 40;
    private const int SHA256_LENGTH = 64;

    public static async ValueTask<StatusOperation?> ReadAsync(string gitDirectory, CancellationToken cancellationToken)
    {
        string rebaseMerge = Path.Combine(path1: gitDirectory, path2: "rebase-merge");

        if (IsRealDirectory(rebaseMerge))
        {
            return await RebaseAsync(
                gitDirectory: gitDirectory,
                folder: rebaseMerge,
                stepFile: "msgnum",
                totalFile: "end",
                cancellationToken: cancellationToken
            );
        }

        string rebaseApply = Path.Combine(path1: gitDirectory, path2: "rebase-apply");

        // git am uses rebase-apply too, but only a rebase leaves the rebasing marker in it
        if (IsRealDirectory(rebaseApply) && IsRealFile(Path.Combine(path1: rebaseApply, path2: "rebasing")))
        {
            return await RebaseAsync(
                gitDirectory: gitDirectory,
                folder: rebaseApply,
                stepFile: "next",
                totalFile: "last",
                cancellationToken: cancellationToken
            );
        }

        string mergeHead = Path.Combine(path1: gitDirectory, path2: "MERGE_HEAD");

        return IsRealFile(mergeHead)
            ? new(
                Kind: MERGE,
                Step: null,
                Total: null,
                Onto: null,
                Branch: null,
                Replaying: null,
                MergeHead: Sha(await ReadLineAsync(path: mergeHead, cancellationToken: cancellationToken))
            )
            : null;
    }

    // REBASE_HEAD sits beside MERGE_HEAD in the git directory, not in the rebase's own folder, and only exists while the
    // rebase is stopped applying a commit
    private static async ValueTask<StatusOperation> RebaseAsync(
        string gitDirectory,
        string folder,
        string stepFile,
        string totalFile,
        CancellationToken cancellationToken
    )
    {
        return new(
            Kind: REBASE,
            Step: Number(await ReadInFolderAsync(folder: folder, name: stepFile, cancellationToken: cancellationToken)),
            Total: Number(
                await ReadInFolderAsync(folder: folder, name: totalFile, cancellationToken: cancellationToken)
            ),
            Onto: Sha(await ReadInFolderAsync(folder: folder, name: "onto", cancellationToken: cancellationToken)),
            Branch: BranchName(
                await ReadInFolderAsync(folder: folder, name: "head-name", cancellationToken: cancellationToken)
            ),
            Replaying: Sha(
                await ReadInFolderAsync(folder: gitDirectory, name: "REBASE_HEAD", cancellationToken: cancellationToken)
            ),
            MergeHead: null
        );
    }

    private static ValueTask<string?> ReadInFolderAsync(string folder, string name, CancellationToken cancellationToken)
    {
        return ReadLineAsync(path: Path.Combine(path1: folder, path2: name), cancellationToken: cancellationToken);
    }

    // The first line of a small, real file, or null
    private static async ValueTask<string?> ReadLineAsync(string path, CancellationToken cancellationToken)
    {
        FileInfo file = new(path);

        if (!file.Exists || file.LinkTarget is not null || file.Length > MAXIMUM_FILE_BYTES)
        {
            return null;
        }

        try
        {
            string text = await File.ReadAllTextAsync(path: path, cancellationToken: cancellationToken);

            return text.Split('\n')[0].TrimEnd('\r');
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Removed or replaced by git as the operation moved on
            return null;
        }
    }

    private static bool IsRealDirectory(string path)
    {
        DirectoryInfo directory = new(path);

        return directory.Exists && directory.LinkTarget is null;
    }

    private static bool IsRealFile(string path)
    {
        FileInfo file = new(path);

        return file.Exists && file.LinkTarget is null;
    }

    private static int? Number(string? text)
    {
        return int.TryParse(s: text, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int number)
            ? number
            : null;
    }

    // A full sha-1 or sha-256 object name in lower case
    private static string? Sha(string? text)
    {
        return text is { Length: SHA1_LENGTH or SHA256_LENGTH } && text.All(IsLowerHex) ? text : null;
    }

    private static bool IsLowerHex(char character)
    {
        return char.IsAsciiDigit(character) || character is >= 'a' and <= 'f';
    }

    // head-name holds refs/heads/<branch>, or "detached HEAD"
    private static string? BranchName(string? text)
    {
        if (text is null || !text.StartsWith(value: GitRefName.HEADS, comparisonType: StringComparison.Ordinal))
        {
            return null;
        }

        string branch = text[GitRefName.HEADS.Length..];

        return GitRefName.IsValid(branch) ? branch : null;
    }
}
