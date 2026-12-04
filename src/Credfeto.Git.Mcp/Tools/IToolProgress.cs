using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tools;

// Tells the client a long call is still running, so it does not give up on it at its own timeout
public interface IToolProgress
{
    ValueTask ReportAsync(string message, CancellationToken cancellationToken);
}
