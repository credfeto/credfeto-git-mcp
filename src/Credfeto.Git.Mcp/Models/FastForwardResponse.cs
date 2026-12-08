using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The current branch after fetching its upstream: Updated is false when the branch already had every commit of its
// upstream, and OldSha equals NewSha then
[DebuggerDisplay("Branch={Branch}, Upstream={Upstream}, OldSha={OldSha}, NewSha={NewSha}, Updated={Updated}")]
public sealed record FastForwardResponse(string Branch, string Upstream, string OldSha, string NewSha, bool Updated);
