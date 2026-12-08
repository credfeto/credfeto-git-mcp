using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// A stash entry and the files it changes, untracked files included; PatchFile is null when it changes no file
[DebuggerDisplay("Entry={Entry}, FileCount={FileCount}")]
public sealed record StashShowResponse(
    StashEntry Entry,
    int FileCount,
    int Insertions,
    int Deletions,
    IReadOnlyList<DiffFile> Files,
    bool Truncated,
    string? PatchFile
);
