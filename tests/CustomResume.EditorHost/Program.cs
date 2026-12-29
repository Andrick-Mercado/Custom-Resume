// Shows the desktop app's pages in an ordinary browser, so that the editor can be tried and tested without Windows.
// Every visit starts with a new draft in a temporary folder. Only for this computer: it has no sign-in.
// Run from the repository: dotnet run --project tests/CustomResume.EditorHost
using CustomResume.EditorHost;
using CustomResume.Library.Infrastructure;
using CustomResume.Library.Infrastructure.Drafts;
using Microsoft.Extensions.FileProviders;
using MudBlazor.Services;

var drafts = Directory.CreateTempSubdirectory("editor-host-").FullName;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.WebHost.UseUrls($"http://127.0.0.1:{Environment.GetEnvironmentVariable("EDITOR_PORT") ?? "8591"}");
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddScoped<ISiteDraft>(services =>
    new SiteDraft(Path.Combine(drafts, Guid.NewGuid().ToString("N")), services.GetRequiredService<ILogger<SiteDraft>>()));
builder.Services.AddScoped<IWebsiteRepo, DraftWebsiteRepo>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddSingleton(new AppInfoRouter(AppInfoRouterType.Maui));

var app = builder.Build();
app.Lifetime.ApplicationStopped.Register(() => Directory.Delete(drafts, recursive: true));

// The desktop app's own files, then the pictures that were added to any of the drafts.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "../../src/CustomResume.Maui/wwwroot")))
});
app.UseRouting(); // After the files, or the next line would take every picture.
app.MapGet("/images/{name}", (string name) =>
    Directory.EnumerateFiles(drafts, "*", SearchOption.AllDirectories).FirstOrDefault(file => Path.GetFileName(file) == name) is { } file
        ? Results.File(file, name.EndsWith(".png") ? "image/png" : "image/jpeg")
        : Results.NotFound());
app.MapStaticAssets();
app.UseAntiforgery();
app.MapRazorComponents<HostPage>().AddInteractiveServerRenderMode();
app.Run();
