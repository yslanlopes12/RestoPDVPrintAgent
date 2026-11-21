using Restopdv.PrintAgent.Core.Models;
namespace Restopdv.PrintAgent.Core.Interfaces;
public interface IConnectionStore
{
    AgentConnection? Load();
    void Save(AgentConnection connection);
}
public interface IAgentApi
{
    Task<AgentConnection> PairAsync(string url,string code,CancellationToken ct);
    Task<AgentConnection> StatusAsync(AgentConnection c,CancellationToken ct);
    Task<DateTimeOffset> RenewAsync(AgentConnection c,string credential,CancellationToken ct);
    Task HeartbeatAsync(AgentConnection c,object[] printers,DateTimeOffset? lastSent,string? error,CancellationToken ct);
    Task<AgentJob?> ClaimAsync(AgentConnection c,string destination,CancellationToken ct);
    Task<AgentTransition> TransitionAsync(AgentConnection c,string id,string token,string action,int? size,CancellationToken ct);
    Task ReconcileAsync(AgentConnection c,string id,string token,CancellationToken ct);
}
public interface IJobPrinterTransport
{
    Task<PrintResult> PrintProductionAsync(string printer,ProductionDocument document,CancellationToken ct);
}
public interface IAgentRuntime
{
    AgentRuntimeStatus Status { get; }
    event Action? Changed;
    Task PairAsync(string url,string code,CancellationToken ct);
    Task<string> AuthorizeCentralAsync(string url,string code,string expectedRestaurant,CancellationToken ct);
    string? InstallationFor(string restaurant);
}
