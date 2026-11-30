using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Type is blob (a file or symlink), tree (a folder) or commit (a submodule)
[DebuggerDisplay("{Mode} {Type} {Path}")]
public sealed record TreeEntry(string Path, string Mode, string Type);
