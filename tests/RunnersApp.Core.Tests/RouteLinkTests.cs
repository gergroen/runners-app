using RunnersApp.Core.Routes;

namespace RunnersApp.Core.Tests;

public class RouteLinkTests
{
    [Theory]
    [InlineData("https://www.runnermaps.nl/route/230997", RouteProvider.RunnerMaps, "230997", "https://www.runnermaps.nl/route/230997")]
    [InlineData("Kijk deze: runnermaps.nl/route/230997?x=1 leuk!", RouteProvider.RunnerMaps, "230997", "https://www.runnermaps.nl/route/230997")]
    [InlineData("http://afstandmeten.nl/index.php?id=3312431", RouteProvider.Afstandmeten, "3312431", "https://www.afstandmeten.nl/index.php?id=3312431")]
    [InlineData("https://www.afstandmeten.nl/?lang=nl&id=1433", RouteProvider.Afstandmeten, "1433", "https://www.afstandmeten.nl/index.php?id=1433")]
    public void Recognises_links(string text, RouteProvider provider, string id, string url)
    {
        Assert.True(RouteLink.TryParse(text, out var link));
        Assert.Equal(new RouteLink(provider, id), link);
        Assert.Equal(url, link.Url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://www.runnermaps.nl/")]
    [InlineData("https://nietrunnermaps.nl/route/1")]
    [InlineData("https://example.com/runnermaps.nl/route/1")]
    [InlineData("https://runnermaps.nl.example.com/route/1")]
    [InlineData("https://www.afstandmeten.nl/index.php?cat=usershow&userid=125521")]
    public void Ignores_other_text(string? text) => Assert.False(RouteLink.TryParse(text, out _));
}
