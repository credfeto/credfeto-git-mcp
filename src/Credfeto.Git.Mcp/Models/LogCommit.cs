using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Date is the author date in strict ISO 8601. Signature is git's %G? letter, only when signatures were asked for
[DebuggerDisplay("{Sha} {Subject}")]
public sealed record LogCommit(string Sha, string Author, string Date, string? Signature, string Subject);
