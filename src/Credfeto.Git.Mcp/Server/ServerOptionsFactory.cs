using System.Collections.Generic;
using System.Reflection;
using ModelContextProtocol.Server;

namespace Credfeto.Git.Mcp.Server;

public static class ServerOptionsFactory
{
    public const string SERVER_NAME = "credfeto-git-mcp";

    public static McpServerOptions Create(string repositoryRoot, IReadOnlyList<McpServerTool> tools)
    {
        McpServerPrimitiveCollection<McpServerTool> collection = [];

        foreach (McpServerTool tool in tools)
        {
            collection.Add(tool);
        }

        return new()
        {
            ServerInfo = new() { Name = SERVER_NAME, Version = Version(typeof(ServerOptionsFactory).Assembly) },
            ServerInstructions = Instructions(repositoryRoot),
            Capabilities = new() { Tools = new() },
            ToolCollection = collection,
        };
    }

    private static string Instructions(string repositoryRoot)
    {
        return "Runs a fixed set of git operations on the repository in "
            + repositoryRoot
            + ", instead of raw git command lines. There is no repository or raw option parameter: every tool works on that repository only, and any path or ref a tool takes is checked before git sees it. status shows the branch and changes, diff summarises a diff and returns the path of a file with the full patch, log lists recent commits and fetch fetches origin. show_file, show_commit, rev_parse, compare, branches, ls_files, ls_tree, identity, origin and ls_remote read files, commits, refs, branches, settings and the origin remote without changing anything, and grep searches the tracked files for a pattern. Large output is written to files under the server's output folder and only their paths are returned.";
    }

    private static string Version(Assembly assembly)
    {
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
    }
}
