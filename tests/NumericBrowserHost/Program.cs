using Microsoft.Extensions.FileProviders;
using NumericBrowserHost;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
var css = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "wwwroot", "css"));
app.UseStaticFiles();
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(css), RequestPath = "/assets" });
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
