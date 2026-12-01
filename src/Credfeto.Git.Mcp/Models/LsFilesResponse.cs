using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Sha is the commit listed, or null when the index and work tree were listed
[DebuggerDisplay("{Path}: {FileCount} files")]
public sealed record LsFilesResponse(
    string? Sha,
    string Path,
    int FileCount,
    IReadOnlyList<FileEntry> Files,
    bool Truncated,
    string? FullListFile
);
