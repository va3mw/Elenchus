namespace Elenchus;

/// How big a change raises a power alarm. The user sets these; zero turns an alarm off.
public static class AlarmLimits
{
    public const int Default = 15;

    public static int PowerDropPercent { get; set; } = Default;
    public static int ReflectedRisePercent { get; set; } = Default;
}
