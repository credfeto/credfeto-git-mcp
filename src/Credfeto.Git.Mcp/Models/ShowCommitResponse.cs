using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Signature is git's %G? letter: G good, B bad, U good with unknown validity, X expired, Y made by an expired key,
// R made by a revoked key, E cannot be checked, N none
[DebuggerDisplay("{Sha}: {Subject}")]
public sealed record ShowCommitResponse(
    string Sha,
    string Author,
    string Date,
    string Signature,
    string Subject,
    string? Body,
    int FileCount,
    int Insertions,
    int Deletions,
    IReadOnlyList<DiffFile> Files,
    bool Truncated,
    string? PatchFile
);
