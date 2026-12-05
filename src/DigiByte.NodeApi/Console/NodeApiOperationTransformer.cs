using System.Text.Json.Nodes;
using DigiByte.NodeApi.Middleware;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace DigiByte.NodeApi.Console;

/// <summary>
/// Tags every OpenAPI operation for the test console (specs/038, research R3, contracts/console-guard.md):
/// <list type="bullet">
/// <item><c>x-nodeapi-access</c>: <c>public</c>, <c>operator</c> (<see cref="OperatorRouteGate"/>) or
/// <c>wallet-scoped</c> (<see cref="WalletScopedRoutes"/>), from the same lists the server enforces.</item>
/// <item><c>x-nodeapi-effect</c>: <c>read</c> or <c>change</c>, from <see cref="ConsoleRouteCatalog"/>.</item>
/// <item><c>x-nodeapi-example</c>: an example request body for POST reads, where one is defined.</item>
/// </list>
/// </summary>
public sealed class NodeApiOperationTransformer : IOpenApiOperationTransformer
{
    public const string AccessExtension = "x-nodeapi-access";
    public const string EffectExtension = "x-nodeapi-effect";
    public const string ExampleExtension = "x-nodeapi-example";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var method = context.Description.HttpMethod ?? "GET";
        var path = "/" + (context.Description.RelativePath ?? "").TrimStart('/');

        var route = ConsoleRouteCatalog.Find(method, path);
        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        operation.Extensions[AccessExtension] = new JsonNodeExtension(JsonValue.Create(AccessOf(path)));
        operation.Extensions[EffectExtension] = new JsonNodeExtension(
            JsonValue.Create(route?.Effect == RouteEffect.Read ? "read" : "change"));
        if (route?.ExampleBody is { } example)
            operation.Extensions[ExampleExtension] = new JsonNodeExtension(JsonNode.Parse(example)!);

        return Task.CompletedTask;
    }

    /// <summary>Who may call a route: the same lists the key gates use, so the console and the server can't disagree.</summary>
    public static string AccessOf(string path) =>
        WalletScopedRoutes.IsWalletScoped(path) ? "wallet-scoped"
        : OperatorRouteGate.IsGated(path) ? "operator"
        : "public";
}
