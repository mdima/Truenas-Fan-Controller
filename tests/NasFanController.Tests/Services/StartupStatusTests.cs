using NasFanController.Services;

namespace NasFanController.Tests.Services;

public class StartupStatusTests
{
    [Fact]
    public void ClearError_ResetsHasError_AfterSetError()
    {
        var status = new StartupStatus();
        status.SetError("title", "detail");
        Assert.True(status.HasError);

        status.ClearError();

        Assert.False(status.HasError);
    }

    [Fact]
    public void ClearError_ResetsErrorTitleAndDetail_ToEmpty()
    {
        var status = new StartupStatus();
        status.SetError("SSH Failed", "Could not connect");

        status.ClearError();

        Assert.Equal(string.Empty, status.ErrorTitle);
        Assert.Equal(string.Empty, status.ErrorDetail);
    }
}
