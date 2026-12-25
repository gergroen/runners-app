using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using RunnersApp.Web;
using RunnersApp.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Bewust geen HttpClient: de app haalt niets op en verstuurt niets.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LocalStore>();
builder.Services.AddSingleton<RunnersData>();
builder.Services.AddSingleton<Device>();
builder.Services.AddSingleton<RecordingSession>();

await builder.Build().RunAsync();
