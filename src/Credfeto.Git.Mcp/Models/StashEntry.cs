using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// One stash entry. Index is its position in the stash, 0 being the newest, Branch is the branch it was made on (null
// when HEAD was detached or git's description of it could not be read) and Message is the message it was saved with,
// or git's "<short sha> <subject>" of the commit it was made on when it was saved without one
[DebuggerDisplay("{Index}: {Branch}: {Message}")]
public sealed record StashEntry(int Index, string Sha, string? Branch, string Message);
