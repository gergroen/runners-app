using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(RunnersApp.E2E.Tests.PublishedSite))]

namespace RunnersApp.E2E.Tests;

/// <summary>
/// Serveert artifacts/site (zie eng/publish.ps1) zoals GitHub Pages dat doet: onder een submap,
/// zonder extra headers, en met 404.html en status 404 voor onbekende adressen.
/// </summary>
public sealed class PublishedSite : IAsyncLifetime
{
    /// <summary>Moet gelijk zijn aan het basispad waarmee eng/publish.ps1 is uitgevoerd.</summary>
    private static readonly string BasePath = Environment.GetEnvironmentVariable("E2E_BASE_PATH") ?? "/runners-app";

    private WebApplication? _server;
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>Anders is het WebKit, de motor van Safari.</summary>
    public bool IsChromium => Browser.BrowserType.Name == BrowserType.Chromium;

    /// <summary>De WebKit van Playwright mist op sommige systemen onderdelen die Safari zelf wel heeft.</summary>
    public bool HasSound { get; private set; }

    public bool HasLockScreen { get; private set; }

    public bool HasDateField { get; private set; }

    public string Url { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        var root = FindSite();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.UsePathBase(BasePath);

        // Net als GitHub Pages de tijd van dit moment; vanzelf is het er een die tot een seconde oud is.
        _server.Use((context, next) =>
        {
            context.Response.Headers.Date = DateTimeOffset.UtcNow.ToString("r");
            return next(context);
        });
        var files = new PhysicalFileProvider(root);
        _server.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        _server.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ServeUnknownFileTypes = true,
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
        });
        _server.Run(async context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(files.GetFileInfo("404.html"));
        });
        await _server.StartAsync();

        // Service workers vereisen een veilige oorsprong; localhost geldt als veilig.
        Url = $"http://localhost:{new Uri(_server.Urls.Single()).Port}{BasePath}/";

        _playwright = await Playwright.CreateAsync();
        Browser = Environment.GetEnvironmentVariable("E2E_BROWSER") == BrowserType.Webkit
            ? await _playwright.Webkit.LaunchAsync()
            : await _playwright.Chromium.LaunchAsync(new()
            {
                // Lokaal bijvoorbeeld msedge, dan hoeft er geen aparte browser te worden gedownload.
                Channel = Environment.GetEnvironmentVariable("E2E_BROWSER_CHANNEL"),
            });

        var page = await Browser.NewPageAsync();
        HasSound = await page.EvaluateAsync<bool>("'AudioContext' in window");
        HasLockScreen = await page.EvaluateAsync<bool>("'MediaSession' in window");
        HasDateField = await page.EvaluateAsync<bool>("Object.assign(document.createElement('input'), { type: 'datetime-local' }).type === 'datetime-local'");
        await page.CloseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }

    private static string FindSite()
    {
        if (Environment.GetEnvironmentVariable("E2E_SITE") is { Length: > 0 } configured)
        {
            return Path.GetFullPath(configured);
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RunnersApp.slnx")))
            {
                var site = Path.Combine(directory.FullName, "artifacts", "site");
                return Directory.Exists(site)
                    ? site
                    : throw new InvalidOperationException("Voer eerst eng/publish.ps1 uit; deze tests draaien op de gepubliceerde site.");
            }
        }

        throw new InvalidOperationException("De map van de repository is niet gevonden.");
    }
}
