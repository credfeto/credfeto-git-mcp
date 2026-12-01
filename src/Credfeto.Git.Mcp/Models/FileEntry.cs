using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// State is tracked, untracked or ignored
[DebuggerDisplay("{State} {Path}")]
public sealed record FileEntry(string Path, string State);
