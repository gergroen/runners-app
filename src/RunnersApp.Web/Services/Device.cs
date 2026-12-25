using Microsoft.JSInterop;

namespace RunnersApp.Web.Services;

public sealed record SharedFile(string Name, string Content);

public sealed record SharedContent(string? Text, SharedFile[] Files);

/// <summary>Browserfuncties waar .NET zelf niet bij kan: delen, downloaden, GPS en scherm aanhouden.</summary>
public sealed class Device(IJSRuntime js)
{
    private readonly Lazy<Task<IJSObjectReference>> _module =
        new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/device.js").AsTask());

    /// <returns><c>shared</c>, <c>cancelled</c> of <c>unsupported</c>.</returns>
    public async Task<string> ShareAsync(string title, string text, string url, string svg, string fileName) =>
        await (await _module.Value).InvokeAsync<string>("share", title, text, url, svg, fileName);

    public async Task<bool> CopyAsync(string text) => await (await _module.Value).InvokeAsync<bool>("copy", text);

    public async Task DownloadAsync(string fileName, string mediaType, string content) =>
        await (await _module.Value).InvokeVoidAsync("download", fileName, mediaType, content);

    public async Task DownloadImageAsync(string fileName, string svg) =>
        await (await _module.Value).InvokeVoidAsync("downloadImage", fileName, svg);

    public async Task<bool> ConfirmAsync(string question) => await js.InvokeAsync<bool>("confirm", question);

    /// <summary>Haalt op wat via het deelmenu van de telefoon is binnengekomen; daarna is het weg.</summary>
    public async Task<SharedContent?> TakeSharedAsync() =>
        await (await _module.Value).InvokeAsync<SharedContent?>("takeShared");

    public async Task WatchPositionAsync(DotNetObjectReference<RecordingSession> listener) =>
        await (await _module.Value).InvokeVoidAsync("watchPosition", listener);

    public async Task StopWatchingAsync() => await (await _module.Value).InvokeVoidAsync("stopWatching");
}

internal static class FileNames
{
    public static string From(string title, string extension)
    {
        var name = string.Concat(title.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');
        while (name.Contains("--", StringComparison.Ordinal))
        {
            name = name.Replace("--", "-", StringComparison.Ordinal);
        }

        return $"{(name.Length == 0 ? "runners-app" : name)}.{extension}";
    }
}
