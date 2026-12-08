using Fiddler.Graphics;
using Fiddler.Formats.Catalog;
using FiddlerWebApp.Services.Diagnostics;
using FiddlerWebApp.Services.Users;
using Serilog;
using UOAS.Application.Collaboration;
using UOAS.Backend.Endpoints;

namespace UOAS.Backend;

public partial class BackendProgram
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
            .AddEnvironmentVariables().AddCommandLine(args);
        builder.AddDiagnosticsLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ResourceLeaseManager>();
        builder.Services.AddSingleton(new UOAS.Application.Storage.StorageRoot(builder.Configuration["Storage:RootDirectory"], builder.Environment.ContentRootPath));
        builder.Services.AddSingleton(services => new UOAS.Application.Storage.WorkspaceSettingsStore(services.GetRequiredService<UOAS.Application.Storage.StorageRoot>(), builder.Configuration, Path.Combine(builder.Environment.ContentRootPath, "App_Data", "workspace-settings")));
        builder.Services.AddSingleton(services => new UOAS.Application.Regions.RegionStore(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "regions"), services.GetRequiredService<ResourceLeaseManager>()));
        builder.Services.AddSingleton(services => new UOAS.Application.Atlas.AtlasService(services.GetRequiredService<UOAS.Application.Storage.WorkspaceSettingsStore>(), Path.Combine(builder.Environment.ContentRootPath, "App_Data", "atlas-cache"), services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping));
        builder.Services.AddSingleton<SkiaAssetRenderer>();
        builder.Services.AddSingleton<Fiddler.Graphics.World.IsometricSceneRenderer>();
        builder.Services.AddSingleton<Fiddler.Graphics.Animations.AnimationRenderer>();
        builder.Services.AddSingleton<ClientDirectoryScanner>();
        builder.Services.AddSingleton(new PluginPackages(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "packages"), builder.Configuration));
        builder.Services.AddSingleton(services => new SharedGumpStore(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "gumps"), services.GetRequiredService<ResourceLeaseManager>()));
        builder.Services.AddSingleton(services => new SharedArtStore(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "art"), services.GetRequiredService<ResourceLeaseManager>()));
        builder.Services.AddSingleton(services => new SharedDocumentStore(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "documents"), services.GetRequiredService<ResourceLeaseManager>()));
        builder.Services.AddOpenApi();
        builder.Services.AddSingleton<CollaborationSessions>();
        builder.Services.AddSingleton<ArchiveImportStore>();
        builder.Services.AddHostedService<CollaborationReaper>();
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy.WithOrigins(builder.Configuration.GetSection("Frontend:Origins").Get<string[]>() ?? ["http://localhost:5178", "http://127.0.0.1:5178"])
                .WithMethods("GET", "POST", "PUT", "DELETE").WithHeaders("Content-Type", "X-UOAS-Session").WithExposedHeaders("ETag")));
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 12 * 1024 * 1024);
        var app = builder.Build();
        // The portal gateway is the only network path into this backend in hosted mode.
        if (builder.Configuration.GetValue<bool>("Portal:Required")) app.Use(async (http, next) => {
            if (http.Request.Path != "/health" && (!Guid.TryParse(http.Request.Headers["X-Portal-Account"], out _) || string.IsNullOrWhiteSpace(http.Request.Headers["X-Portal-Name"]))) {
                http.Response.StatusCode = 401; return;
            }
            await next(http);
        });
        app.UseCors();
        app.UseSerilogRequestLogging();
        app.MapGet("/health", () => Results.Ok(new { service = "UOAS.Backend", status = "ready" }));
        app.MapCollaboration();
        app.MapOpenApi("/api/openapi/{documentName}.json");
        await app.RunAsync();
    }
}
