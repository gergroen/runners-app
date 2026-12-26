#:property PublishAot=false

// Maakt van de uitvoer van `dotnet publish` een map die klaar is voor GitHub Pages.
//
//   dotnet run eng/prepare-site.cs -- <map met wwwroot> <basispad>
//
// 1. Zet <base href> op het pad van de repository, bijvoorbeeld /runners-app/.
// 2. Voegt een Content-Security-Policy toe, met de hash van de importmap die de build invult.
//    connect-src dwingt af wat de app belooft: behalve de kaartdienst PDOK en de weerdienst Open-Meteo is er geen adres bereikbaar.
// 3. Werkt de hash van index.html bij in het manifest van de service worker. Zonder deze stap
//    klopt de integriteitscontrole niet meer en installeert de offline versie nooit.
// 4. Zet index.html ook neer als 404.html, delen/index.html en meedoen/index.html, zodat rechtstreekse adressen werken.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

if (args is not [var site, var basePath])
{
    Console.Error.WriteLine("Gebruik: dotnet run eng/prepare-site.cs -- <map met wwwroot> <basispad>");
    return 1;
}

basePath = basePath.Trim('/') is { Length: > 0 } path ? $"/{path}/" : "/";
if (!Regex.IsMatch(basePath, "^/([A-Za-z0-9._-]+/)*$"))
{
    Console.Error.WriteLine($"Ongeldig basispad: {basePath}");
    return 1;
}

var indexFile = Path.Combine(site, "index.html");
var manifestFile = Path.Combine(site, "service-worker-assets.js");

// Een browser zet regeleinden om naar \n voordat hij de hash van een script berekent; op Windows
// schrijft de build \r\n en zou de hash hieronder dus niet kloppen.
var html = File.ReadAllText(indexFile).ReplaceLineEndings("\n");

html = ReplaceOnce(html, "<base href=\"/\" />", $"<base href=\"{basePath}\" />");

var importMap = Regex.Match(html, "<script type=\"importmap\">(?<json>.*?)</script>", RegexOptions.Singleline);
if (!importMap.Success || importMap.Groups["json"].Length == 0)
{
    throw new InvalidOperationException("De importmap ontbreekt; is index.html door dotnet publish verwerkt?");
}

string[] policy =
[
    "default-src 'none'",
    $"script-src 'self' 'wasm-unsafe-eval' '{Hash(Encoding.UTF8.GetBytes(importMap.Groups["json"].Value))}'",
    "style-src 'self'",
    "img-src 'self' data: blob: https://service.pdok.nl",
    "media-src blob:",
    "connect-src 'self' https://api.pdok.nl https://service.pdok.nl https://api.open-meteo.com",
    "manifest-src 'self'",
    "worker-src 'self'",
    "base-uri 'self'",
    "form-action 'self'",
];
html = ReplaceOnce(
    html,
    "<meta charset=\"utf-8\" />",
    $"<meta charset=\"utf-8\" />\n    <meta http-equiv=\"Content-Security-Policy\" content=\"{string.Join("; ", policy)}\" />");

var indexBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(html);
File.WriteAllBytes(indexFile, indexBytes);

const string Prefix = "self.assetsManifest = ";
var script = File.ReadAllText(manifestFile).Trim();
if (!script.StartsWith(Prefix, StringComparison.Ordinal))
{
    throw new InvalidOperationException("Onverwachte inhoud van service-worker-assets.js.");
}

var manifest = JsonNode.Parse(script[Prefix.Length..].TrimEnd(';'))!.AsObject();
var assets = manifest["assets"]!.AsArray().Select(a => a!.AsObject()).ToList();
assets.Single(a => (string)a["url"]! == "index.html")["hash"] = Hash(indexBytes);

// De versie bepaalt de cachenaam, dus die moet meeveranderen met de nieuwe index.html.
var fingerprint = string.Join('\n', assets.Select(a => $"{a["url"]} {a["hash"]}").Order(StringComparer.Ordinal));
manifest["version"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))[..12];
File.WriteAllText(manifestFile, $"{Prefix}{manifest.ToJsonString()};\n");

// Controleer het hele manifest nu, in plaats van bij de eerste bezoeker.
foreach (var asset in assets)
{
    var file = Path.Combine(site, (string)asset["url"]!);
    if (!File.Exists(file) || Hash(File.ReadAllBytes(file)) != (string)asset["hash"]!)
    {
        throw new InvalidOperationException($"{asset["url"]} ontbreekt of heeft een andere hash dan in het manifest.");
    }
}

File.WriteAllBytes(Path.Combine(site, "404.html"), indexBytes);
foreach (var page in (string[])["delen", "meedoen"])
{
    Directory.CreateDirectory(Path.Combine(site, page));
    File.WriteAllBytes(Path.Combine(site, page, "index.html"), indexBytes);
}

var size = Directory.EnumerateFiles(site, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
Console.WriteLine($"Site klaar voor {basePath}: {assets.Count} bestanden, {size / 1048576.0:0.0} MB, versie {manifest["version"]}.");
return 0;

static string Hash(byte[] content) => $"sha256-{Convert.ToBase64String(SHA256.HashData(content))}";

static string ReplaceOnce(string text, string search, string replacement) =>
    text.Split(search).Length == 2
        ? text.Replace(search, replacement, StringComparison.Ordinal)
        : throw new InvalidOperationException($"Verwacht precies een keer in index.html: {search}");
