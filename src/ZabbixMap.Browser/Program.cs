using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using ZabbixMap.UI.Services;

[assembly: SupportedOSPlatform("browser")]

namespace ZabbixMap.Browser;

static class Program
{
    static Task Main(string[] args)
    {
        // Before the app starts: settings and credentials are read while the main view is built.
        Settings.BrowserStore = new BrowserStorage();
#if !DEBUG
        // The published site may run on shared computers: only the session stays in localStorage.
        Settings.PasswordStorageAllowed = false;
#endif
        return BuildAvaloniaApp().WithInterFont().StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<ZabbixMap.UI.App>();
}
