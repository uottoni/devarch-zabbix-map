using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZabbixMap.Core;

public sealed class ZabbixApiException(string message) : Exception(message);

/// <summary>JSON-RPC client. Detects the server version and adapts to the differences between API generations.</summary>
public sealed class ZabbixClient : IZabbixClient, IDisposable
{
    readonly HttpClient _http;
    readonly Uri _endpoint;
    string? _token;
    int _nextId;

    public Version ServerVersion { get; private set; } = new(0, 0);
    public string BaseUrl { get; }
    /// <summary>API token or, after a password login, the session id the server returned.</summary>
    public string? AuthToken => _token;

    public ZabbixClient(string url, bool ignoreCertificateErrors = false, HttpMessageHandler? handler = null)
    {
        BaseUrl = NormalizeBaseUrl(url);
        _endpoint = new Uri(BaseUrl + "/api_jsonrpc.php");
        // The browser's fetch handler supports neither custom handlers nor certificate overrides.
        if (OperatingSystem.IsBrowser()) handler ??= new HttpClientHandler();
        handler ??= ignoreCertificateErrors
            ? new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator }
            : new HttpClientHandler();
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    public static string NormalizeBaseUrl(string url)
    {
        url = url.Trim().TrimEnd('/');
        if (url.EndsWith("/api_jsonrpc.php", StringComparison.OrdinalIgnoreCase))
            url = url[..^"/api_jsonrpc.php".Length];
        if (!url.Contains("://")) url = "https://" + url;
        return url;
    }

    // Header auth exists from 6.4 on; the "auth" body field was removed in 7.2.
    bool UsesBearer => ServerVersion >= new Version(6, 4);
    // Selement "elements" array replaced "elementid" in 3.4.
    bool UsesElementsArray => ServerVersion >= new Version(3, 4);
    // Availability moved from host to interface in 5.4; login's "user" became "username" there too.
    bool UsesInterfaceAvailability => ServerVersion >= new Version(5, 4);
    public bool UsesExpressionMacros => ServerVersion >= new Version(5, 4);

    public async Task ConnectWithTokenAsync(string token, CancellationToken ct = default)
    {
        await DetectVersionAsync(ct);
        _token = token;
        await CallAsync("host.get", new JsonObject { ["countOutput"] = true, ["limit"] = 1 }, ct);
    }

    public async Task ConnectWithPasswordAsync(string user, string password, CancellationToken ct = default)
    {
        await DetectVersionAsync(ct);
        var result = await CallAsync("user.login", new JsonObject
        {
            [UsesInterfaceAvailability ? "username" : "user"] = user,
            ["password"] = password,
        }, ct, anonymous: true);
        _token = result.GetValue<string>();
    }

    async Task DetectVersionAsync(CancellationToken ct)
    {
        var raw = (await CallAsync("apiinfo.version", new JsonArray(), ct, anonymous: true)).GetValue<string>();
        ServerVersion = Version.Parse(string.Join('.', raw.Split('.', '-').Take(2)));
    }

    public async Task<JsonNode> CallAsync(string method, JsonNode parameters, CancellationToken ct = default, bool anonymous = false)
    {
        var json = JsonNode.Parse(await PostAsync(method, parameters, ct, anonymous)) ?? throw new ZabbixApiException("Resposta vazia do servidor.");
        if (json["error"] is { } error)
            throw new ZabbixApiException($"{method}: {error["message"]} {error["data"]}".Trim());
        return json["result"] ?? throw new ZabbixApiException($"{method}: resposta sem resultado.");
    }

    readonly Dictionary<string, (string Text, int Cut, object Result)> _polled = [];

    /// <summary>
    /// A polled call read with JsonDocument, far lighter than JsonNode on the large lists in the WebAssembly build. When the answer is
    /// identical to the previous poll (the usual case; only the trailing request id differs) the parsed result is reused, skipping the parse.
    /// </summary>
    async Task<T> PollAsync<T>(string method, JsonNode parameters, Func<JsonElement, T> read, CancellationToken ct) where T : class
    {
        var text = await PostAsync(method, parameters, ct, anonymous: false);
        var cut = text.LastIndexOf("\"id\"", StringComparison.Ordinal);
        if (cut < 0) cut = text.Length;
        if (_polled.TryGetValue(method, out var last) && last.Cut == cut && text.AsSpan(0, cut).SequenceEqual(last.Text.AsSpan(0, cut)))
            return (T)last.Result;

        using var doc = JsonDocument.Parse(text);
        var value = read(ResultOf(method, doc));
        _polled[method] = (text, cut, value);
        return value;
    }

    static JsonElement ResultOf(string method, JsonDocument doc)
    {
        if (doc.RootElement.TryGetProperty("error", out var error))
            throw new ZabbixApiException($"{method}: {error.Text("message")} {error.Text("data")}".Trim());
        return doc.RootElement.TryGetProperty("result", out var result)
            ? result
            : throw new ZabbixApiException($"{method}: resposta sem resultado.");
    }

    async Task<string> PostAsync(string method, JsonNode parameters, CancellationToken ct, bool anonymous)
    {
        using var response = await SendAsync(method, parameters, ct, anonymous);
        return await response.Content.ReadAsStringAsync(ct);
    }

    async Task<HttpResponseMessage> SendAsync(string method, JsonNode parameters, CancellationToken ct, bool anonymous)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = parameters,
            ["id"] = Interlocked.Increment(ref _nextId),
        };
        if (!anonymous && _token != null && !UsesBearer) body["auth"] = _token;

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        // String in, string out: trim-safe, which the WebAssembly build needs.
        request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json-rpc");
        if (!anonymous && _token != null && UsesBearer)
            request.Headers.Authorization = new("Bearer", _token);

        var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return response;
    }

    public async Task<IReadOnlyList<MapSummary>> GetMapsAsync(CancellationToken ct = default)
    {
        var result = await CallAsync("map.get", new JsonObject { ["output"] = "extend", ["sortfield"] = "name" }, ct);
        return result.AsArray().Select(m => new MapSummary(m.Str("sysmapid"), m.Str("name"))).ToList();
    }

    public async Task<SysMap?> GetMapAsync(string id, CancellationToken ct = default)
    {
        var result = await CallAsync("map.get", new JsonObject
        {
            ["sysmapids"] = new JsonArray(id),
            ["output"] = "extend",
            ["selectSelements"] = "extend",
            ["selectLinks"] = "extend",
        }, ct);
        return result.AsArray().FirstOrDefault() is JsonObject o ? SysMap.FromJson(o) : null;
    }

    public async Task<string> CreateMapAsync(string name, CancellationToken ct = default)
    {
        var result = await CallAsync("map.create", new JsonArray(new JsonObject { ["name"] = name, ["width"] = 1600, ["height"] = 1000 }), ct);
        return result["sysmapids"]![0]!.ToString();
    }

    public async Task SaveMapAsync(SysMap map, CancellationToken ct = default)
    {
        await CallAsync("map.update", new JsonArray(map.ToUpdateJson(UsesElementsArray)), ct);
        map.IsDirty = false;
    }

    public async Task DeleteMapAsync(string id, CancellationToken ct = default) =>
        await CallAsync("map.delete", new JsonArray(id), ct);

    public async Task<string> GetDefaultIconIdAsync(CancellationToken ct = default)
    {
        var images = await CallAsync("image.get", new JsonObject { ["output"] = new JsonArray("imageid", "name"), ["filter"] = new JsonObject { ["imagetype"] = 1 } }, ct);
        var all = images.AsArray();
        var chosen = all.FirstOrDefault(i => i.Str("name").Contains("Router", StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
        return chosen?.Str("imageid") ?? throw new ZabbixApiException("O servidor não tem ícones cadastrados (image.get), necessários para criar elementos.");
    }

    public async Task<IReadOnlyList<HostGroupInfo>> GetHostGroupsAsync(CancellationToken ct = default)
    {
        return await PollAsync("hostgroup.get", new JsonObject
        {
            ["output"] = new JsonArray("groupid", "name"),
            ["selectHosts"] = new JsonArray("hostid"),
            ["sortfield"] = "name",
        }, ReadGroups, ct);
    }

    static IReadOnlyList<HostGroupInfo> ReadGroups(JsonElement result)
    {
        var groups = new List<HostGroupInfo>();
        foreach (var g in result.EnumerateArray())
        {
            var hostIds = new List<string>();
            if (g.TryGetProperty("hosts", out var hosts) && hosts.ValueKind == JsonValueKind.Array)
                foreach (var h in hosts.EnumerateArray()) hostIds.Add(h.Text("hostid"));
            if (hostIds.Count > 0) groups.Add(new HostGroupInfo(g.Text("groupid"), g.Text("name"), hostIds));
        }
        return groups;
    }

    public async Task<IReadOnlyList<HostInfo>> GetHostsAsync(CancellationToken ct = default)
    {
        // Only the fields the app reads. host.get with output=extend returns dozens per host, and this list is polled.
        var output = UsesInterfaceAvailability
            ? new JsonArray("hostid", "host", "name", "status")
            : new JsonArray("hostid", "host", "name", "status", "available", "snmp_available", "ipmi_available", "jmx_available");
        var interfaces = UsesInterfaceAvailability
            ? new JsonArray("main", "useip", "ip", "dns", "available")
            : new JsonArray("main", "useip", "ip", "dns");
        return await PollAsync("host.get", new JsonObject { ["output"] = output, ["selectInterfaces"] = interfaces, ["sortfield"] = "name" }, ReadHosts, ct);
    }

    IReadOnlyList<HostInfo> ReadHosts(JsonElement result)
    {
        var hosts = new List<HostInfo>();
        foreach (var h in result.EnumerateArray())
        {
            // One pass over the properties: a lookup per field rescans the object, which adds up over thousands of hosts.
            string id = "", host = "", name = "", status = "", ip = "";
            var legacy = new string?[4];
            var states = new List<string>();
            JsonElement? first = null, main = null;
            foreach (var p in h.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "hostid": id = p.Value.AsText(); break;
                    case "host": host = p.Value.AsText(); break;
                    case "name": name = p.Value.AsText(); break;
                    case "status": status = p.Value.AsText(); break;
                    case "available": legacy[0] = p.Value.AsText(); break;
                    case "snmp_available": legacy[1] = p.Value.AsText(); break;
                    case "ipmi_available": legacy[2] = p.Value.AsText(); break;
                    case "jmx_available": legacy[3] = p.Value.AsText(); break;
                    case "interfaces" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var i in p.Value.EnumerateArray())
                        {
                            first ??= i;
                            if (main == null && i.Text("main") == "1") main = i;
                            if (UsesInterfaceAvailability && i.Text("available") != "0") states.Add(i.Text("available"));
                        }
                        break;
                }
            }
            main ??= first;
            if (main is { } m) ip = m.Text("useip") == "0" ? m.Text("dns") : m.Text("ip");
            hosts.Add(new HostInfo(id, host, name.Length > 0 ? name : host, ip, status == "0", IsUnavailable(legacy, states)));
        }
        return hosts;
    }

    bool IsUnavailable(string?[] legacyStates, List<string> interfaceStates)
    {
        if (UsesInterfaceAvailability) return interfaceStates.Count > 0 && interfaceStates.All(a => a == "2");
        var legacy = legacyStates.Where(a => a is "1" or "2").ToList();
        return legacy.Count > 0 && legacy.All(a => a == "2");
    }

    public async Task<IReadOnlyList<TriggerInfo>> GetActiveTriggersAsync(CancellationToken ct = default)
    {
        return await PollAsync("trigger.get", new JsonObject
        {
            ["output"] = new JsonArray("triggerid", "description", "priority", "lastchange"),
            ["monitored"] = true,
            ["skipDependent"] = true,
            ["expandDescription"] = true,
            ["filter"] = new JsonObject { ["value"] = 1 },
            ["selectHosts"] = new JsonArray("hostid"),
            ["sortfield"] = "priority",
            ["sortorder"] = "DESC",
        }, ReadTriggers, ct);
    }

    static IReadOnlyList<TriggerInfo> ReadTriggers(JsonElement result)
    {
        var triggers = new List<TriggerInfo>();
        foreach (var t in result.EnumerateArray())
        {
            var hostIds = new List<string>();
            if (t.TryGetProperty("hosts", out var hosts) && hosts.ValueKind == JsonValueKind.Array)
                foreach (var h in hosts.EnumerateArray()) hostIds.Add(h.Text("hostid"));
            triggers.Add(new TriggerInfo(t.Text("triggerid"), t.Text("description"), t.Int("priority"),
                DateTimeOffset.FromUnixTimeSeconds(t.Int("lastchange")), hostIds));
        }
        return triggers;
    }

    public async Task<IReadOnlyList<ItemInfo>> GetItemsAsync(IEnumerable<string> hostIds, string? keySearch = null, CancellationToken ct = default)
    {
        var ids = new JsonArray(hostIds.Distinct().Select(i => (JsonNode)i!).ToArray());
        if (ids.Count == 0) return [];
        var query = new JsonObject
        {
            ["hostids"] = ids,
            ["output"] = new JsonArray("itemid", "hostid", "name", "key_", "lastvalue", "units"),
            ["monitored"] = true,
        };
        if (keySearch != null) query["search"] = new JsonObject { ["key_"] = keySearch };
        var result = await CallAsync("item.get", query, ct);
        return result.AsArray().Select(i => new ItemInfo(i.Str("hostid"), i.Str("name"), i.Str("key_"), i.Str("lastvalue"), i.Str("units"))).ToList();
    }

    public async Task<IReadOnlyList<HostItem>> GetHostItemsAsync(string hostId, CancellationToken ct = default)
    {
        var query = new JsonObject
        {
            ["hostids"] = new JsonArray(hostId),
            ["output"] = new JsonArray("itemid", "name", "key_", "lastvalue", "prevvalue", "lastclock", "units", "value_type"),
            ["monitored"] = true,
            ["sortfield"] = "name",
        };
        // 5.4 replaced applications with tags and moved value maps onto the item.
        if (UsesExpressionMacros)
        {
            query["selectTags"] = new JsonArray("tag", "value");
            query["selectValueMap"] = new JsonArray("mappings");
        }
        else query["selectApplications"] = new JsonArray("name");

        // A core router has thousands of items: read them with JsonDocument, and in slices, so the single-threaded
        // WebAssembly build keeps painting and answering the mouse meanwhile.
        // Parsed straight from the bytes: going through a string would transcode megabytes twice.
        using var response = await SendAsync("item.get", query, ct, anonymous: false);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var result = ResultOf("item.get", doc);
        var items = new List<HostItem>(result.GetArrayLength());
        var tagCache = new Dictionary<(string, string), ItemTag>();
        var valueMaps = new Dictionary<string, Dictionary<string, string>>();
        var noValueMap = new Dictionary<string, string>();

        ItemTag Tag(string name, string value) =>
            tagCache.TryGetValue((name, value), out var tag) ? tag : tagCache[(name, value)] = new ItemTag(name, value);

        foreach (var i in result.EnumerateArray())
        {
            if (items.Count % 100 == 99) await Task.Delay(1, ct);

            var tags = new List<ItemTag>();
            if (i.TryGetProperty(UsesExpressionMacros ? "tags" : "applications", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var t in list.EnumerateArray())
                    tags.Add(UsesExpressionMacros ? Tag(t.Text("tag"), t.Text("value")) : Tag("component", t.Text("name")));

            var valueMap = noValueMap;
            // Items without a value map answer with an empty array instead of an object.
            if (i.TryGetProperty("valuemap", out var map) && map.ValueKind == JsonValueKind.Object &&
                map.TryGetProperty("mappings", out var mappings) && mappings.ValueKind == JsonValueKind.Array)
            {
                var raw = mappings.GetRawText();
                if (!valueMaps.TryGetValue(raw, out valueMap))
                {
                    valueMap = valueMaps[raw] = new Dictionary<string, string>();
                    foreach (var m in mappings.EnumerateArray()) valueMap.TryAdd(m.Text("value"), m.Text("newvalue"));
                }
            }

            var clock = i.Int("lastclock");
            items.Add(new HostItem(i.Text("itemid"), i.Text("name"), i.Text("key_"), i.Text("lastvalue"), i.Text("prevvalue"),
                clock > 0 ? DateTimeOffset.FromUnixTimeSeconds(clock) : null, i.Text("units"), i.Int("value_type"), tags, valueMap));
        }
        return items;
    }

    /// <summary>Raw history up to a day; hourly trend averages beyond that, as the Zabbix graphs do.</summary>
    public async Task<IReadOnlyList<HistoryPoint>> GetHistoryAsync(HostItem item, TimeSpan period, CancellationToken ct = default)
    {
        if (!item.IsNumeric) return [];
        var from = DateTimeOffset.UtcNow - period;
        var useTrends = period > TimeSpan.FromDays(1) && ServerVersion >= new Version(3, 0);
        var query = new JsonObject
        {
            ["itemids"] = new JsonArray(item.Id),
            ["time_from"] = from.ToUnixTimeSeconds(),
        };
        if (useTrends)
        {
            query["output"] = new JsonArray("clock", "value_avg");
        }
        else
        {
            query["history"] = item.ValueType;
            query["output"] = "extend";
            query["sortfield"] = "clock";
            query["sortorder"] = "ASC";
            query["limit"] = 10000;
        }
        var result = await CallAsync(useTrends ? "trend.get" : "history.get", query, ct);
        return result.AsArray()
            .Select(p => (Clock: p.Int("clock"), Raw: p.Str(useTrends ? "value_avg" : "value")))
            .Where(p => double.TryParse(p.Raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            .Select(p => new HistoryPoint(DateTimeOffset.FromUnixTimeSeconds(p.Clock), double.Parse(p.Raw, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(p => p.Time)
            .ToList();
    }

    public void Dispose() => _http.Dispose();
}

static class JsonExt
{
    public static string Str(this JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    public static int Int(this JsonNode? node, string key) => int.TryParse(node.Str(key), out var v) ? v : 0;

    /// <summary>String or number property as text, "" when missing: the JsonElement counterpart of <see cref="Str"/>.</summary>
    public static string Text(this JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(), _ => "" }
            : "";
    public static string AsText(this JsonElement v) =>
        v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(), _ => "" };
    public static int Int(this JsonElement element, string key) => int.TryParse(element.Text(key), out var v) ? v : 0;
}
