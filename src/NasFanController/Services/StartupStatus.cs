namespace NasFanController.Services;

public class StartupStatus
{
    public bool HasError { get; private set; }
    public string ErrorTitle { get; private set; } = string.Empty;
    public string ErrorDetail { get; private set; } = string.Empty;

    public void SetError(string title, string detail)
    {
        HasError = true;
        ErrorTitle = title;
        ErrorDetail = detail;
    }

    public void ClearError()
    {
        HasError = false;
        ErrorTitle = string.Empty;
        ErrorDetail = string.Empty;
    }
}
