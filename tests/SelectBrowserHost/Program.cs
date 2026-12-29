using Microsoft.Extensions.FileProviders;
using SelectBrowserHost;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
var cssPath = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "wwwroot", "css"));
app.UseStaticFiles();
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(cssPath), RequestPath = "/select-assets" });
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();