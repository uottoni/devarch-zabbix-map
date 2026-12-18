using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZabbixMap.UI.Services;

/// <summary>Source-generated JSON: the trimmed WebAssembly build cannot use reflection-based serialization.</summary>
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>Where the browser build keeps its data (the page's localStorage); the desktop uses files and the OS keyring.</summary>
public interface IKeyValueStore
{
    string? Get(string key);
    void Set(string key, string value);
    void Remove(string key);
}

/// <summary>Persisted connection preferences. Credentials live in <see cref="ISecretStore"/>, never here.</summary>
public sealed class Settings
{
    /// <summary>Offered in the connection dialog until a server has been saved.</summary>
    public const string DefaultUrl = "https://zabbix.rznet.com.br";

    /// <summary>Set by the browser host before the app starts.</summary>
    public static IKeyValueStore? BrowserStore { get; set; }
    const string BrowserKey = "zabbixmap.settings";

    /// <summary>False in the published web build: only the session is stored, never the password.</summary>
    public static bool PasswordStorageAllowed { get; set; } = true;

    public string Url { get; set; } = "";
    public string User { get; set; } = "";
    public bool IgnoreCertificateErrors { get; set; }
    public string LastMapId { get; set; } = "";
    /// <summary>True when the stored secret is a session from a password login (it can expire), false for an API token.</summary>
    public bool SessionLogin { get; set; }

    /// <summary>Only read, to migrate tokens saved in plain text by earlier versions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Token { get; set; }

    public static string Directory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZabbixMap");
    public static string FilePath => Path.Combine(Directory, "settings.json");

    public static Settings Load()
    {
        if (OperatingSystem.IsBrowser())
        {
            try
            {
                return BrowserStore?.Get(BrowserKey) is { } json ? JsonSerializer.Deserialize(json, SettingsJson.Default.Settings) ?? new() : new();
            }
            catch (JsonException)
            {
                return new();
            }
        }
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.Settings) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save()
    {
        if (!OperatingSystem.IsBrowser()) WritePrivate(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        else BrowserStore?.Set(BrowserKey, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
    }

    /// <summary>Writes a file readable only by the current user (permission set before the content goes in).</summary>
    public static void WritePrivate(string path, string content)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(path, content);
    }
}
