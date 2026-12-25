using System.Xml;
using System.Xml.Linq;

namespace RunnersApp.Core.Tracks;

internal static class SafeXml
{
    /// <exception cref="ImportException">De tekst is geen geldige XML.</exception>
    public static XElement Load(string xml, string format)
    {
        try
        {
            // Geen DTD's of externe verwijzingen: het bestand komt van buiten.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF', ' ', '\r', '\n', '\t')), settings);
            return XDocument.Load(reader).Root!;
        }
        catch (XmlException e)
        {
            throw new ImportException($"Dit is geen geldig {format}-bestand.", e);
        }
    }
}
