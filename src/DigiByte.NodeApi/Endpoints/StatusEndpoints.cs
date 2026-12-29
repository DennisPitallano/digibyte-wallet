using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Endpoints;

/// <summary>
/// <c>GET /api/status</c>: the shared reading behind the status page (specs/038-nodeapi-status-console/contracts/status-endpoint.md).
/// Public, no key. Sits beside <c>/api/health</c> and does not replace it.
/// </summary>
public static class StatusEndpoints
{
    public static RouteGroupBuilder MapStatusEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/status", GetStatus)
            .WithName("GetNodeStatus")
            .WithTags("System")
            .WithSummary("Shared node status reading for the status page");
        group.MapGet("/status/history", GetHistory)
            .WithName("GetNodeStatusHistory")
            .WithTags("System")
            .WithSummary("Peers, waiting transactions and the DGB price over the last day, one reading every 5 minutes");
        return group;
    }

    private static IResult GetHistory(StatusHistory history, TimeProvider clock, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Json(new { everySeconds = (int)StatusHistory.Every.TotalSeconds, points = history.Points(clock.GetUtcNow()) });
    }

    private static async Task<IResult> GetStatus(NodeStatusService status, HttpContext http)
    {
        var snapshot = await status.GetAsync();
        // The server's shared reading handles freshness; never let a browser or proxy cache it.
        http.Response.Headers.CacheControl = "no-store";
        return Results.Json(snapshot, statusCode: snapshot.HttpStatus);
    }
}
