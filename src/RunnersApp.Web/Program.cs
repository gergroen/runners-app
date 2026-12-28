using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using RunnersApp.Web;
using RunnersApp.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Voor PdokClient en LocalWeather, en voor de tijd van de eigen site. Het beveiligingsbeleid (eng/prepare-site.cs) staat geen andere adressen toe.
builder.Services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
builder.Services.AddSingleton<MapCache>();
builder.Services.AddSingleton<PdokClient>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LocalStore>();
builder.Services.AddSingleton<RunnersData>();
builder.Services.AddSingleton<OfflineMaps>();
builder.Services.AddSingleton<LocalWeather>();
builder.Services.AddSingleton<Device>();
builder.Services.AddSingleton<BackupFile>();
builder.Services.AddSingleton<SiteClock>();
builder.Services.AddSingleton<RecordingSession>();

await builder.Build().RunAsync();
