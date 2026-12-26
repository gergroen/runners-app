namespace RunnersApp.Web.Components;

/// <summary>
/// Wacht tot er even niets meer verandert. Tekst die komt of gaat, schuift de rest van een formulier op. Gebeurt dat meteen,
/// dan schuift Bewaren weg onder de vinger die er net op drukt, en gaat die tik verloren.
/// </summary>
public sealed class Lull
{
    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(250);

    private int _latest;

    /// <summary>Geeft <c>false</c> als er intussen weer iets is veranderd; dan is die laatste wijziging aan de beurt.</summary>
    public async Task<bool> WaitAsync()
    {
        var mine = ++_latest;
        await Task.Delay(Length);
        return mine == _latest;
    }
}
