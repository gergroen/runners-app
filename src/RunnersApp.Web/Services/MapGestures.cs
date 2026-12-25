using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using RunnersApp.Web.Components;

namespace RunnersApp.Web.Services;

/// <summary>De gebaren op een kaart, uit js/map.js. Meldt ze aan de <c>JSInvokable</c>-methodes van <see cref="LiveMap"/>.</summary>
public sealed class MapGestures(IJSRuntime js, LiveMap map) : IDisposable
{
    private readonly DotNetObjectReference<LiveMap> _map = DotNetObjectReference.Create(map);
    private IJSInProcessObjectReference? _gestures;
    private bool _disposed;

    public async Task AttachAsync(ElementReference svg)
    {
        await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/map.js");

        // Tijdens het laden kan de loper al naar een andere pagina zijn; dan is er geen kaart meer.
        if (!_disposed)
        {
            _gestures = await module.InvokeAsync<IJSInProcessObjectReference>("attach", svg, _map);
        }
    }

    /// <summary>De nieuwe tekening staat er. Synchroon, anders verspringt de kaart zichtbaar.</summary>
    public void Settle() => _gestures?.InvokeVoid("settle");

    public void Dispose()
    {
        _disposed = true;
        _gestures?.InvokeVoid("detach");
        _gestures?.Dispose();
        _map.Dispose();
    }
}
