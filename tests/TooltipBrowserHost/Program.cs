using Microsoft.Extensions.FileProviders;
using TooltipBrowserHost;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
var assets = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "wwwroot"));
app.UseStaticFiles();
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(assets) });
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
