using RunnersApp.Core.Activities;

namespace RunnersApp.Web;

internal static class Labels
{
    public static string Name(this ActivityType type) => type switch
    {
        ActivityType.LongRun => "Lange duurloop",
        ActivityType.Interval => "Interval",
        ActivityType.Race => "Wedstrijd",
        ActivityType.Recovery => "Herstelloop",
        _ => "Duurloop",
    };
}
