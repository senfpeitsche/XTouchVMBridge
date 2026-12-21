namespace XTouchVMBridge.Core.Models;

public class HomeAssistantConfig
{
    public string Url { get; set; } = "";

    public string AccessToken { get; set; } = "";

    public bool IsConfigured() => Url.Length > 0 && AccessToken.Length > 0;

    public void Normalize()
    {
        Url = Url?.Trim().TrimEnd('/') ?? "";
        if (Url.Length > 0 && !Url.Contains("://"))
            Url = "http://" + Url;
        AccessToken = AccessToken?.Trim() ?? "";
    }
}
