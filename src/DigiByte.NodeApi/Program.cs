// Startup lives in NodeApiApp so the tests can run the same pipeline.
var app = DigiByte.NodeApi.NodeApiApp.Build(WebApplication.CreateBuilder(args));
app.Run();

/// <summary>Entry point; exposed for tests.</summary>
public partial class Program;
