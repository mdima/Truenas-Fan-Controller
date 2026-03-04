using NasFanController.Data;
using NasFanController.Services;

namespace NasFanController.Tests.Services;

[Trait("Category", "Unit")]
public class DashboardNotificationServiceTests
{
    [Fact]
    public void NotifyReading_WithSubscriber_RaisesOnReadingWithSameReading()
    {
        var sut = new DashboardNotificationService();
        var expected = new SystemReading(
            Timestamp: DateTimeOffset.UtcNow,
            CpuTempCelsius: 55.0,
            CpuUsagePercent: 30.0,
            FanRpm: 1200,
            PwmValue: 128);

        SystemReading? received = null;
        sut.OnReading += r => received = r;

        sut.NotifyReading(expected);

        Assert.Equal(expected, received);
    }

    [Fact]
    public void NotifyReading_WithNoSubscribers_DoesNotThrow()
    {
        var sut = new DashboardNotificationService();
        var reading = new SystemReading(
            Timestamp: DateTimeOffset.UtcNow,
            CpuTempCelsius: 40.0,
            CpuUsagePercent: 10.0,
            FanRpm: 900,
            PwmValue: 80);

        var exception = Record.Exception((Action)(() => sut.NotifyReading(reading)));

        Assert.Null(exception);
    }
}
