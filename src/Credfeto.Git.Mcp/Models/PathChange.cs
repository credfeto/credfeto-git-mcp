using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Before and After are git's two-letter index and work tree states (such as ".M", "A.", "??"); null means the path was
// clean, or not there at all
[DebuggerDisplay("{Path}: {Before} -> {After}")]
public sealed record PathChange(string Path, string? Before, string? After);
