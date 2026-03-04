namespace NasFanController.Data;

public sealed record SystemReading(
    DateTimeOffset Timestamp,
    double CpuTempCelsius,    // converted from millidegrees in monitoring service
    double CpuUsagePercent,   // 0.0-100.0
    int FanRpm,
    int PwmValue
);
