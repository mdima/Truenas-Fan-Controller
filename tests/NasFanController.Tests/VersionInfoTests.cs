using NasFanController;
using Xunit;

namespace NasFanController.Tests;

public class VersionInfoTests
{
    [Fact]
    public void Short_IsVMajorMinorFormat()
    {
        // e.g. "v1.2" — driven by the csproj <Version>.
        Assert.Matches(@"^v\d+\.\d+$", VersionInfo.Short);
    }
}
