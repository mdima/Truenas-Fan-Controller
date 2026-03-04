using Bunit;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class WarningBannerTests : TestContext
{
    // Stubs for FAN-03 — filled in by Plan 03 Task 1
    // Test: Warning banner visible when PWM slider < 40
    // Test: Warning banner hidden when PWM slider >= 40
}
