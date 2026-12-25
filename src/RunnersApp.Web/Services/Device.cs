using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using RunnersApp.Core.Intervals;

namespace RunnersApp.Web.Services;

public sealed record PickedFile(string Name, long Size, IJSObjectReference Content);

public sealed record SharedContent(string? Text, PickedFile[] Files);

/// <summary>Browserfuncties waar .NET zelf niet bij kan: delen, downloaden, GPS, geluid en scherm aanhouden.</summary>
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

    /// <summary>Neemt de gekozen bestanden over uit een <c>input type="file"</c>, zonder ze al te lezen.</summary>
    public async Task<PickedFile[]> TakeFilesAsync(ElementReference input) =>
        await (await _module.Value).InvokeAsync<PickedFile[]>("takeFiles", input);

    public async Task<Stream> OpenAsync(PickedFile file) => new PickedFileStream(await _module.Value, file);

    /// <summary>Haalt op wat via het deelmenu van de telefoon is binnengekomen; daarna is het weg.</summary>
    public async Task<SharedContent?> TakeSharedAsync() =>
        await (await _module.Value).InvokeAsync<SharedContent?>("takeShared");

    public async Task WatchPositionAsync(DotNetObjectReference<RecordingSession> listener) =>
        await (await _module.Value).InvokeVoidAsync("watchPosition", listener);

    /// <summary>Houdt het scherm aan zonder GPS.</summary>
    public async Task KeepAwakeAsync() => await (await _module.Value).InvokeVoidAsync("keepAwake");

    /// <summary>Stopt de GPS en laat het scherm weer uitgaan.</summary>
    public async Task StopWatchingAsync() => await (await _module.Value).InvokeVoidAsync("stopWatching");

    /// <summary>
    /// Zet geluid klaar en rekent het fluitje vast uit. Een browser staat dat pas toe na een tik, dus roep dit aan voordat de gebruiker
    /// op de knop drukt waarna het geluid moet klinken.
    /// </summary>
    public async Task EnableSoundAsync()
    {
        await (await _module.Value).InvokeVoidAsync("enableSound");
        _ = Whistle.For(null);
    }

    public async Task DisableSoundAsync() => await (await _module.Value).InvokeVoidAsync("disableSound");

    /// <returns><c>false</c> als de browser het geluid tegenhoudt.</returns>
    public async Task<bool> PlaySoundAsync(float[] samples, int sampleRate) =>
        await (await _module.Value).InvokeAsync<bool>("playSound", MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), sampleRate);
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
