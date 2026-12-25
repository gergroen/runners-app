namespace RunnersApp.Core.Tracks;

/// <summary>Een bestand is niet te lezen; de melding is bedoeld voor de gebruiker.</summary>
public sealed class ImportException : Exception
{
    public ImportException()
    {
    }

    public ImportException(string message)
        : base(message)
    {
    }

    public ImportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
