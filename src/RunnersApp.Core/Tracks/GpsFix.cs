namespace RunnersApp.Core.Tracks;

/// <summary>Een meting zoals de telefoon hem doorgeeft.</summary>
/// <param name="Latitude">Breedtegraad.</param>
/// <param name="Longitude">Lengtegraad.</param>
/// <param name="AccuracyMeters">Zoveel kan de plek ernaast zitten.</param>
/// <param name="Elevation">Hoogte in meters, als de telefoon die weet.</param>
/// <param name="Speed">Snelheid in meters per seconde. Komt van de GPS zelf en is veel preciezer dan het verschil tussen twee plekken, maar niet elke telefoon geeft hem.</param>
/// <param name="Time">Het moment van de meting, op de klok van de GPS.</param>
public readonly record struct GpsFix(
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    double? Elevation,
    double? Speed,
    DateTimeOffset Time);
