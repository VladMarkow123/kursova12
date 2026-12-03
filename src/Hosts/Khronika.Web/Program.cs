using System.Globalization;
using Khronika.Hosting;
using Khronika.Web.Components;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("uk-UA");
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("uk-UA");

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Профіль lite: усе в одному процесі (docs/02 §2.6).
builder.Services.AddKhronika(builder.Configuration);
builder.Services.AddKhronikaWorkers();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapGet("/health/ready", async (StartupWorker startup) =>
{
    var done = await Task.WhenAny(startup.Ready, Task.Delay(100)) == startup.Ready;
    return done ? Results.Ok("ready") : Results.StatusCode(503);
});
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
