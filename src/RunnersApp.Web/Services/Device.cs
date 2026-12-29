using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

public sealed record PickedFile(string Name, long Size, IJSObjectReference Content);

public sealed record SharedContent(string? Text, PickedFile[] Files);

/// <summary>Browserfuncties waar .NET zelf niet bij kan: delen, downloaden, GPS, geluid en scherm aanhouden.</summary>
public sealed class Device(IJSRuntime js)
{
    private readonly Lazy<Task<IJSObjectReference>> _module =
        new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/device.js").AsTask());

    /// <summary>Opent het deelmenu, met een afbeelding als die er is.</summary>
    /// <returns><c>shared</c>, <c>cancelled</c> of <c>unsupported</c>.</returns>
    public async Task<string> ShareAsync(string title, string text, string url, string? svg = null, string? fileName = null) =>
        await (await _module.Value).InvokeAsync<string>("share", title, text, url, svg, fileName);

    public async Task<bool> CopyAsync(string text) => await (await _module.Value).InvokeAsync<bool>("copy", text);

    public async Task DownloadAsync(string fileName, string mediaType, string content) =>
        await (await _module.Value).InvokeVoidAsync("download", fileName, mediaType, content);

    public async Task DownloadImageAsync(string fileName, string svg) =>
        await (await _module.Value).InvokeVoidAsync("downloadImage", fileName, svg);

    public async Task<bool> ConfirmAsync(string question) => await js.InvokeAsync<bool>("confirm", question);

    /// <summary>Wacht tot er niets meer wordt ingedrukt.</summary>
    public async Task WaitForReleaseAsync() => await (await _module.Value).InvokeVoidAsync("released");

    /// <summary>Begint een nieuw scherm bovenaan, met de focus op de kop.</summary>
    public async Task ShowTopAsync(ElementReference heading) => await (await _module.Value).InvokeVoidAsync("showTop", heading);

    /// <summary>Springt naar het eerste veld dat niet klopt.</summary>
    public async Task FocusFirstProblemAsync() => await (await _module.Value).InvokeVoidAsync("focusFirstProblem");

    /// <summary>Neemt de gekozen bestanden over uit een <c>input type="file"</c>, zonder ze al te lezen.</summary>
    public async Task<PickedFile[]> TakeFilesAsync(ElementReference input) =>
        await (await _module.Value).InvokeAsync<PickedFile[]>("takeFiles", input);

    public async Task<Stream> OpenAsync(PickedFile file) => new PickedFileStream(await _module.Value, file);

    /// <summary>Haalt op wat via het deelmenu van de telefoon is binnengekomen; daarna is het weg.</summary>
    public async Task<SharedContent?> TakeSharedAsync() =>
        await (await _module.Value).InvokeAsync<SharedContent?>("takeShared");

    public async Task WatchPositionAsync(DotNetObjectReference<RecordingSession> listener) =>
        await (await _module.Value).InvokeVoidAsync("watchPosition", listener);

    /// <summary>Vraagt eenmalig waar het apparaat is; <c>null</c> als dat niet mag of niet lukt.</summary>
    public async Task<TrackPoint?> GetPositionAsync() =>
        await (await _module.Value).InvokeAsync<double[]?>("getPosition") is [var latitude, var longitude] ? new TrackPoint(latitude, longitude) : null;

    /// <summary>Houdt het scherm aan zonder GPS.</summary>
    public async Task KeepAwakeAsync(DotNetObjectReference<RecordingSession> listener) =>
        await (await _module.Value).InvokeVoidAsync("keepAwake", listener);

    /// <summary>
    /// Vult onderweg het hele scherm en zet de terugknop uit. Een browser vult het scherm alleen vanuit een tik; valt het
    /// weg, dan doet de volgende tik het weer.
    /// </summary>
    public async Task SetUnderwayAsync(bool isUnderway) => await (await _module.Value).InvokeVoidAsync("setUnderway", isUnderway);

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

    /// <summary>
    /// Zoekt een Nederlandse stem die op het apparaat zelf staat, zodat er niets naar buiten gaat. De volgende tik op
    /// Start of Verder geeft hem vast toestemming om later te praten.
    /// </summary>
    /// <returns><c>false</c> als het apparaat zo'n stem niet heeft.</returns>
    public async Task<bool> PrepareVoiceAsync() => await (await _module.Value).InvokeAsync<bool>("prepareVoice");

    public async Task SayAsync(string text) => await (await _module.Value).InvokeVoidAsync("say", text);

    /// <returns><c>false</c> als de browser het geluid tegenhoudt.</returns>
    public async Task<bool> PlaySoundAsync(float[] samples, int sampleRate) =>
        await (await _module.Value).InvokeAsync<bool>("playSound", MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), sampleRate);

    /// <summary>
    /// Zet het geluid van een heel schema klaar. Het begint in de tik op een knop met <c>data-play-track</c>,
    /// of met <see cref="PlayTrackAsync"/>.
    /// </summary>
    public async Task LoadTrackAsync(DotNetObjectReference<RecordingSession> listener, string title, WhistleTrack track, TimeSpan position)
    {
        byte[][] sounds = [.. track.Cues.Select(c => c.Sound).Distinct()];
        var cues = track.Cues.Select(c => new TrackCue(Array.IndexOf(sounds, c.Sound), c.QuietBytes)).ToArray();
        await (await _module.Value).InvokeVoidAsync(
            "loadTrack", listener, title, track.Header, WhistleTrack.Quiet, sounds, cues, position.TotalSeconds);
    }

    /// <returns><c>false</c> als de browser het geluid tegenhoudt.</returns>
    public async Task<bool> PlayTrackAsync(TimeSpan position) =>
        await (await _module.Value).InvokeAsync<bool>("playTrack", position.TotalSeconds);

    /// <summary>
    /// Laat het geluid de klok volgen, ook als het onderbroken was, en haalt pauzeren en overslaan van het
    /// vergrendelscherm. Met <c>null</c> is alles weer gewoon.
    /// </summary>
    public async Task FollowGroupAsync(DateTimeOffset? startedAt) =>
        await (await _module.Value).InvokeVoidAsync("followGroup", startedAt?.ToUnixTimeMilliseconds());

    public async Task PauseTrackAsync() => await (await _module.Value).InvokeVoidAsync("pauseTrack");

    public async Task UnloadTrackAsync() => await (await _module.Value).InvokeVoidAsync("unloadTrack");

    private sealed record TrackCue(int Sound, int QuietBytes);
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
