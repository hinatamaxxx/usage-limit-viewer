using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace UsageLimitViewer;

// Reads the monthly Google AI Ultra allowance using Pi's saved OAuth access token.
// The token is only sent to generativelanguage.googleapis.com and is never stored or logged by this app.
internal static class PiGoogleUltraUsage
{
    internal const string ProviderName = "Google AI Ultra";
    internal static string NotFoundMessage => L.T("Pi の Google AI Ultra が未ログインです");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static DateTimeOffset retryAfter = DateTimeOffset.MinValue;

    // Monthly allowance changes slowly; poll at most every 2 minutes unless the reader explicitly refreshes.
    internal static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ManualInterval = TimeSpan.FromSeconds(15);

    private static string CredentialsPath
    {
        get
        {
            var agentDir = Environment.GetEnvironmentVariable("PI_CODING_AGENT_DIR");
            var folder = string.IsNullOrWhiteSpace(agentDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pi", "agent")
                : agentDir;
            return Path.Combine(folder, "auth.json");
        }
    }

    private static string CachePath => Path.Combine(Preferences.Folder, "pi-google-ultra-cache.json");
    internal static bool HasCredentials => File.Exists(CredentialsPath);

    // Last successful reading (quota numbers only, never credentials), so restarts or token idle show grayed values.
    internal static Reading? LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(CachePath));
            var captured = doc.RootElement.TryGetProperty("captured_at", out var t) && t.TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : DateTimeOffset.MinValue;
            if (!doc.RootElement.TryGetProperty("usage", out var usage)) return null;
            var reading = Parse(usage, captured);
            return reading.Quotas.Count > 0 ? reading : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentOutOfRangeException) { return null; }
    }

    private static void SaveCache(JsonElement usage, DateTimeOffset captured)
    {
        try
        {
            Directory.CreateDirectory(Preferences.Folder);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(new { captured_at = captured.ToUnixTimeMilliseconds(), usage }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static async Task<Reading> ReadLive(CancellationToken stop, bool force = false)
    {
        if (LoadCache() is { } cached && DateTimeOffset.UtcNow - cached.Updated < (force ? ManualInterval : MinimumInterval)) return cached;
        if (DateTimeOffset.UtcNow < retryAfter) throw new IOException(L.T("Google AI Ultra の使用状況の取得を一時的に控えています"));
        var token = ReadToken() ?? throw new IOException(NotFoundMessage);
        if (token.Access.Length == 0) throw new IOException(L.T("Pi で再ログインしてください（/login google-ai-ultra）"));
        // Leave DPoP token renewal to Pi itself so we never collide with its nonce state or embed its OAuth client.
        if (token.Expires <= DateTimeOffset.UtcNow)
        {
            if (string.IsNullOrEmpty(token.Refresh)) throw new IOException(L.T("Pi で再ログインしてください（/login google-ai-ultra）"));
            throw new IOException(L.T("Pi を使うと更新を再開します"));
        }
        var response = await SendUsage(token.Access, stop);
        // If Pi refreshed the token while we were reading it, retry once with the newer access token.
        if (response.StatusCode == HttpStatusCode.Unauthorized && ReadToken() is { Access.Length: > 0 } latest && latest.Access != token.Access)
        {
            response.Dispose();
            response = await SendUsage(latest.Access, stop);
        }
        using var _ = response;
        if (response.StatusCode == (HttpStatusCode)429)
        {
            var delay = response.Headers.RetryAfter?.Delta is { } d && d > TimeSpan.FromMinutes(2) ? d : TimeSpan.FromMinutes(2);
            retryAfter = DateTimeOffset.UtcNow + delay;
            throw new IOException(L.T("Google AI Ultra の使用状況の取得を一時的に控えています"));
        }
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IOException(L.T("Pi で再ログインしてください（/login google-ai-ultra）"));
        if (!response.IsSuccessStatusCode) throw new IOException(L.T("Google AI Ultra の使用状況を取得できません"));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var now = DateTimeOffset.UtcNow;
        var reading = Parse(doc.RootElement, now);
        if (reading.Quotas.Count > 0) SaveCache(doc.RootElement, now);
        return reading;
    }

    private static async Task<HttpResponseMessage> SendUsage(string access, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1alpha:getUsagePerUserQuota");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("UsageLimitViewer/" + typeof(PiGoogleUltraUsage).Assembly.GetName().Version?.ToString(3));
        return await Http.SendAsync(request, stop);
    }

    internal readonly record struct Token(string Access, string? Refresh, DateTimeOffset Expires);

    private static Token? ReadToken()
    {
        try { return File.Exists(CredentialsPath) ? ParseToken(File.ReadAllText(CredentialsPath)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static Token? ParseToken(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("google-ai-ultra", out var oauth) || oauth.ValueKind != JsonValueKind.Object)
                return null;
            if (oauth.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() != "oauth")
                return null;
            if (!oauth.TryGetProperty("access", out var access) || access.ValueKind != JsonValueKind.String)
                return null;
            var expires = oauth.TryGetProperty("expires", out var e) && e.TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : DateTimeOffset.MaxValue;
            var refresh = oauth.TryGetProperty("refresh", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            return new Token(access.GetString()!, refresh, expires);
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException) { return null; }
    }

    internal static Reading Parse(JsonElement root, DateTimeOffset captured)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("remainingPercentage", out var rem) || !rem.TryGetDouble(out var remaining) ||
            !Compat.IsFinite(remaining))
        {
            return new Reading(ProviderName, [], captured, L.T("Google AI Ultra の残量は利用できません"), L.T("Pi経由"));
        }
        remaining = Compat.Clamp(remaining, 0, 100);
        DateTimeOffset? reset = null;
        if (root.TryGetProperty("resetTime", out var r) && r.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
        {
            reset = at;
        }
        string? detail = null;
        if (remaining < 100 && root.TryGetProperty("modelUsages", out var usages) && usages.ValueKind == JsonValueKind.Array)
        {
            var shares = new List<(string Model, double Used)>();
            foreach (var item in usages.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("modelId", out var m) || m.ValueKind != JsonValueKind.String ||
                    !item.TryGetProperty("usedPercentage", out var u) || !u.TryGetDouble(out var used) ||
                    !Compat.IsFinite(used)) continue;
                var modelId = m.GetString()!.Trim();
                var clamped = Compat.Clamp(used, 0, 100);
                if (modelId.Length > 0 && clamped > 0) shares.Add((modelId, clamped));
            }
            if (shares.Count > 0)
            {
                var summary = string.Join(" · ", shares.OrderByDescending(s => s.Used).Select(s => $"{s.Model} {s.Used:0.#}%"));
                detail = L.F("内訳: {shares}", ("shares", summary));
            }
        }
        return new Reading(ProviderName, [new Quota("月間", remaining, reset, QuotaKind.Monthly)], captured, Source: L.T("Pi経由"), Detail: detail);
    }
}
