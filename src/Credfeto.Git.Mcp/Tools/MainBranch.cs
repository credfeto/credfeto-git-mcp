using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tools;

// The branch the tools compare the current branch with: origin/main when it has been fetched, else the local main
public static class MainBranch
{
    public const string NAME = "main";
    public const string MISSING = "There is no origin/main or main branch to compare with";

    public static async ValueTask<string> FindAsync(ToolContext context, CancellationToken cancellationToken)
    {
        string[] candidates =
        [
            GitRefName.RemoteBranch(remote: ToolContext.ORIGIN, branch: NAME),
            GitRefName.Branch(NAME),
        ];

        foreach (string candidate in candidates)
        {
            if (
                await GitRefs.ExistsAsync(
                    git: context.CreateGit(),
                    fullRef: candidate,
                    cancellationToken: cancellationToken
                )
            )
            {
                return candidate;
            }
        }

        throw new ToolFailedException(MISSING);
    }
}
