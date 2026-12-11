namespace Elenchus;

/// The unit temperatures are shown in. The raw log files keep what the radio reported.
public static class Temperature
{
    public static bool Fahrenheit { get; set; }

    public static string Letter => Fahrenheit ? "F" : "C";

    /// A meter reading, whatever unit the radio used, in Celsius.
    public static double Celsius(double value, string unit) => unit == "degF" ? (value - 32) * 5 / 9 : value;

    /// Celsius in the chosen unit.
    public static double Chosen(double celsius) => Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    /// A meter table row in the chosen unit. Rows that are not temperatures are unchanged.
    public static MeterRow Show(MeterRow row)
    {
        if (row.Unit is not ("degC" or "degF")) return row;
        double? Convert(double? v) => v is { } x ? Chosen(Celsius(x, row.Unit)) : null;
        return row with { Unit = "deg" + Letter, Value = Convert(row.Value), Min = Convert(row.Min), Max = Convert(row.Max) };
    }
}
