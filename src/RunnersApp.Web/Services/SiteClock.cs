using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using RunnersApp.Core.Sharing;

namespace RunnersApp.Web.Services;

/// <summary>
/// Vergelijkt de klok van dit apparaat met die van de site waar de app vandaan komt. Zo horen lopers het
/// fluitje ook tegelijk als hun telefoons niet precies gelijk staan.
/// </summary>
public sealed class SiteClock(HttpClient http, NavigationManager navigation, TimeProvider time)
{
    private const int MaxQuestions = 10;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    /// <returns>Hoeveel dit apparaat achterloopt; nul als het gelijk loopt, of als het zonder internet niet te zeggen valt.</returns>
    public async Task<TimeSpan> GetBehindAsync()
    {
        var comparison = new ClockComparison();
        using var timeout = new CancellationTokenSource(Patience);
        try
        {
            for (var i = 0; i < MaxQuestions && !comparison.IsPrecise; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(Pause, timeout.Token);
                }

                // HEAD en niet GET: anders antwoordt de service worker met een bewaard bestand en een oude tijd.
                using var request = new HttpRequestMessage(HttpMethod.Head, navigation.BaseUri);
                request.SetBrowserRequestCache(BrowserRequestCache.NoStore);
                var sent = time.GetUtcNow();
                using var response = await http.SendAsync(request, timeout.Token);
                if (response.Headers.Date is not { } server)
                {
                    break;
                }

                comparison.Add(sent, time.GetUtcNow(), server);
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            // Wat er al gemeten is, blijft bruikbaar.
        }

        return comparison.Behind;
    }
}
