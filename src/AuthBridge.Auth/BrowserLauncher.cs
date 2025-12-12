using System.Diagnostics;

namespace AuthBridge.Auth;

public static class BrowserLauncher
{
    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                Process.Start("explorer", url);
            }
            catch
            {
            }
        }
    }
}
