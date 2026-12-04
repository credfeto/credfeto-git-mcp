using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Pushed is false when origin, git or the pre-push hook refused the push: NewSha is then null and ExitCode says how git
// ended. OldSha is origin's branch as origin reported it just before the push, null when it had no such branch.
// OutputFile holds everything git and the hooks printed; RemoteMessages are the lines origin sent back
[DebuggerDisplay("Pushed={Pushed}, Branch={Branch}, OldSha={OldSha}, NewSha={NewSha}, ExitCode={ExitCode}")]
public sealed record PushResponse(
    bool Pushed,
    string Remote,
    string Branch,
    string? OldSha,
    string? NewSha,
    bool UpstreamSet,
    int? ExitCode,
    string OutputFile,
    IReadOnlyList<string> RemoteMessages,
    bool RemoteMessagesTruncated
);
