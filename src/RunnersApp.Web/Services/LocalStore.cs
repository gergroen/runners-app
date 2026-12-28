using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.JSInterop;

namespace RunnersApp.Web.Services;

/// <summary>De browser kon niet lezen of schrijven; de melding is voor de gebruiker.</summary>
public sealed class StorageException(string message, Exception innerException) : Exception(message, innerException);

public readonly record struct StoreChange(string Store, string Key, string? Value)
{
    public static StoreChange Put<T>(string store, string key, T value, JsonTypeInfo<T> type) =>
        new(store, key, JsonSerializer.Serialize(value, type));

    public static StoreChange Delete(string store, string key) => new(store, key, null);
}

/// <summary>Dunne laag over IndexedDB, de enige plek waar gegevens worden bewaard.</summary>
public sealed class LocalStore(IJSRuntime js)
{
    private readonly Lazy<Task<IJSObjectReference>> _module =
        new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/storage.js").AsTask());

    /// <summary>Roept <c>OnChangedElsewhere</c> aan als een ander tabblad iets bewaart of wist.</summary>
    public async Task ListenAsync<T>(DotNetObjectReference<T> listener)
        where T : class =>
        await (await _module.Value).InvokeVoidAsync("listen", listener);

    public async Task<T[]> GetAllAsync<T>(string store, JsonTypeInfo<T[]> type) =>
        JsonSerializer.Deserialize(await RunAsync("Lezen", m => m.InvokeAsync<byte[]>("getAll", store)), type)!;

    public async Task<T?> GetAsync<T>(string store, string key, JsonTypeInfo<T> type)
        where T : class =>
        await GetTextAsync(store, key) is { } json ? JsonSerializer.Deserialize(json, type) : null;

    public async Task<string?> GetTextAsync(string store, string key) =>
        await RunAsync("Lezen", m => m.InvokeAsync<string?>("get", store, key));

    /// <summary>Voert alle wijzigingen uit in een transactie: alles of niets.</summary>
    public async Task WriteAsync(params IReadOnlyCollection<StoreChange> changes) =>
        await RunAsync("Opslaan", m => m.InvokeAsync<bool>(
            "write",
            changes.Select(c => c.Store).ToArray(),
            changes.Select(c => c.Key).ToArray(),
            changes.Select(c => c.Value).ToArray()));

    public async Task ClearAsync() => await RunAsync("Wissen", m => m.InvokeAsync<bool>("clear"));

    /// <summary>Vraagt de browser de gegevens niet op te ruimen als de schijf volloopt.</summary>
    public async Task<bool> PersistAsync() => await RunAsync("Beveiligen", m => m.InvokeAsync<bool>("persist"));

    private async Task<T> RunAsync<T>(string action, Func<IJSObjectReference, ValueTask<T>> call)
    {
        try
        {
            return await call(await _module.Value);
        }
        catch (JSException e)
        {
            throw new StorageException(
                $"{action} is niet gelukt. Mogelijk is de opslag vol of blokkeert een privévenster het bewaren van gegevens.",
                e);
        }
    }
}
