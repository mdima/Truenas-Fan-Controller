namespace NasFanController.Helpers;

/// <summary>
/// Static helper for temperature-to-CSS-class and temperature-to-color mappings.
/// Used by Index.razor for color-coded temperature display and sparkline coloring.
/// Thresholds per MON-02: green &lt; 50C, orange &lt; 70C, red &gt;= 70C.
/// </summary>
public static class TemperatureHelper
{
    /// <summary>
    /// Returns the CSS class for the given temperature value.
    /// Null or missing values default to "temp-red" as a safety indicator.
    /// </summary>
    public static string GetColorClass(double? tempCelsius) => tempCelsius switch
    {
        < 50 => "temp-green",
        < 70 => "temp-orange",
        _    => "temp-red"
    };

    /// <summary>
    /// Returns the hex color string for sparkline rendering matching temperature thresholds.
    /// </summary>
    public static string GetSparklineColor(double? tempCelsius) => tempCelsius switch
    {
        < 50 => "#51cf66",
        < 70 => "#ff922b",
        _    => "#ff6b6b"
    };
}
