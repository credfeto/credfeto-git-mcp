using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The work tree after switch, create_branch or switch_to_pr: Branch is null when HEAD is detached (a pull request is
// checked out by its sha), Sha is the commit HEAD is now on, Created says whether a local branch was made and Upstream
// is the branch's upstream (such as origin/feature), null when it has none
[DebuggerDisplay("Branch={Branch}, Sha={Sha}, Created={Created}, Upstream={Upstream}")]
public sealed record SwitchResponse(string? Branch, bool Detached, string Sha, bool Created, string? Upstream);
