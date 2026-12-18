using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using ZabbixMap.UI.Services;

namespace ZabbixMap.Browser;

/// <summary>The page's localStorage, through the functions main.js publishes as globalThis.zbxStorage.</summary>
[SupportedOSPlatform("browser")]
sealed partial class BrowserStorage : IKeyValueStore
{
    [JSImport("globalThis.zbxStorage.get")]
    private static partial string? GetItem(string key);

    [JSImport("globalThis.zbxStorage.set")]
    private static partial void SetItem(string key, string value);

    [JSImport("globalThis.zbxStorage.remove")]
    private static partial void RemoveItem(string key);

    public string? Get(string key) => GetItem(key);
    public void Set(string key, string value) => SetItem(key, value);
    public void Remove(string key) => RemoveItem(key);
}
