using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The entry the push added, always at index 0
[DebuggerDisplay("Entry={Entry}")]
public sealed record StashPushResponse(StashEntry Entry);
