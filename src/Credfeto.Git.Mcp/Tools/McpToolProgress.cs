using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Credfeto.Git.Mcp.Tools;

// Sends notifications/progress for the token the client gave on its tools/call, counting up so progress only increases
public sealed class McpToolProgress : IToolProgress
{
    private readonly McpServer _server;
    private readonly ProgressToken _token;
    private int _count;

    public McpToolProgress(McpServer server, ProgressToken token)
    {
        this._server = server;
        this._token = token;
    }

    public async ValueTask ReportAsync(string message, CancellationToken cancellationToken)
    {
        int count = Interlocked.Increment(ref this._count);

        await this._server.NotifyProgressAsync(
            progressToken: this._token,
            progress: new ProgressNotificationValue { Progress = count, Message = message },
            options: null,
            cancellationToken: cancellationToken
        );
    }
}
