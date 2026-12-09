using System;
using System.Collections.Generic;
using System.Linq;
using ModelContextProtocol.Server;

namespace Credfeto.Git.Mcp.Tools;

public static class ToolCatalog
{
    public static IReadOnlyList<McpServerTool> Create(ToolContext context)
    {
        // Sort order: the order the tools were added, newest last (Sort puts them in name order)
        return Sort([
            new StatusTool(context),
            new DiffTool(context),
            new LogTool(context),
            new FetchTool(context),
            new RevParseTool(context),
            new ShowFileTool(context),
            new ShowCommitTool(context),
            new CompareTool(context),
            new BranchesTool(context),
            new LsFilesTool(context),
            new IdentityTool(context),
            new OriginTool(context),
            new LsRemoteTool(context),
            new LsTreeTool(context),
            new AddTool(context),
            new RestoreTool(context),
            new RmTool(context),
            new MvTool(context),
            new ApplyTool(context),
            new CommitTool(context),
            new AmendMessageTool(context),
            new PushTool(context),
            new SwitchTool(context),
            new CreateBranchTool(context),
            new SwitchToPrTool(context),
            new FastForwardTool(context),
            new DeleteBranchTool(context),
            new RebaseOnMainTool(context),
            new RebaseContinueTool(context),
            new RebaseAbortTool(context),
            new StashPushTool(context),
            new StashListTool(context),
            new StashShowTool(context),
            new StashPopTool(context),
            new GrepTool(context),
        ]);
    }

    // The server's tool collection lists tools in the order they were added, so sorting here, in one place, keeps
    // tools/list in name order however the tools above are declared
    public static IReadOnlyList<McpServerTool> Sort(IEnumerable<McpServerTool> tools)
    {
        return
        [
            .. tools.OrderBy(
                keySelector: static tool => tool.ProtocolTool.Name,
                comparer: StringComparer.OrdinalIgnoreCase
            ),
        ];
    }
}
