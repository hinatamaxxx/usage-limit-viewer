using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace UsageLimitViewer;

// Reads subscription limits for every configured provider from the running T3 Code server via `t3 usage limits`.
// Credentials stay inside T3 Code; this app never reads tokens, secrets, or emails.
internal static class T3Usage
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();
    private static string CachePath => Path.Combine(Preferences.Folder, "t3-usage-cache.json");

    internal static string T3HomeDirectory
    {
        get
        {
            var env = CleanPathSegment(Environment.GetEnvironmentVariable("T3CODE_HOME"));
            return env ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".t3");
        }
    }

    internal static string? FindCli() => FindCli(T3HomeDirectory, Environment.GetEnvironmentVariable("PATH") ?? "");

    internal static string? FindCli(string? t3Home, string pathVariable)
    {
        var bundled = SafeCombine(CleanPathSegment(t3Home), "bin", "t3.cmd");
        if (bundled != null && File.Exists(bundled)) return bundled;
        foreach (var raw in pathVariable.Split([Path.PathSeparator], StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = SafeCombine(CleanPathSegment(raw), "t3.cmd");
            if (candidate != null && File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string? CleanPathSegment(string? value)
    {
        var cleaned = value?.Trim().Trim('"').Trim();
        if (cleaned is not { Length: > 0 } || cleaned.IndexOfAny(InvalidPathChars) >= 0) return null;
        return cleaned;
    }

    private static string? SafeCombine(string? root, params string[] parts)
    {
        if (root is not { Length: > 0 }) return null;
        try
        {
            var path = root;
            foreach (var part in parts) path = Path.Combine(path, part);
            return path;
        }
        catch (ArgumentException) { return null; }
    }

    internal static bool CanOpenT3Code() => FindDesktopExecutable() != null;

    internal static void OpenT3Code()
    {
        try
        {
            if (FindDesktopExecutable() is { } exe)
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
        }
        catch { }
    }

    private static string? FindDesktopExecutable()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] preferred = ["T3 Code (Nightly).exe", "T3 Code (Beta).exe", "T3 Code (Alpha).exe", "T3 Code.exe"];
        foreach (var dir in new[]
        {
            Path.Combine(local, "Programs", "t3code"),
            Path.Combine(local, "Programs", "T3 Code"),
            Path.Combine(programFiles, "t3code"),
            Path.Combine(programFiles, "T3 Code"),
        })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var name in preferred)
            {
                var full = Path.Combine(dir, name);
                if (File.Exists(full)) return full;
            }
            try
            {
                var fallback = Directory.EnumerateFiles(dir, "T3 Code*.exe", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f =>
                    {
                        var n = Path.GetFileName(f);
                        return !n.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) &&
                               !n.Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
                               !n.Contains("Updater", StringComparison.OrdinalIgnoreCase);
                    });
                if (fallback != null) return fallback;
            }
            catch { }
        }
        return null;
    }

    internal static List<Reading> LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return [];
            var cached = JsonSerializer.Deserialize<List<Reading>>(File.ReadAllText(CachePath));
            return cached?.Where(r => !string.IsNullOrWhiteSpace(r.Provider) && r.Quotas.Count > 0).ToList() ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    internal static void SaveCache(IReadOnlyList<Reading> readings)
    {
        try
        {
            var valid = readings.Where(r => !string.IsNullOrWhiteSpace(r.Provider) && r.Quotas.Count > 0)
                .Select(r => r with { Error = null }).ToList();
            if (valid.Count == 0) return;
            Directory.CreateDirectory(Preferences.Folder);
            var temp = CachePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(valid));
            File.Copy(temp, CachePath, overwrite: true);
            File.Delete(temp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static async Task<List<Reading>> ReadLive(CancellationToken stop)
    {
        var cli = FindCli() ?? throw new IOException(L.T("T3 Code をインストールして起動してください"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(CommandTimeout);
        var ct = timeout.Token;

        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var psi = new ProcessStartInfo(cmd, $"/d /s /c \"\"{cli}\" usage limits\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Directory.Exists(T3HomeDirectory) ? T3HomeDirectory : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        using var proc = Process.Start(psi) ?? throw new IOException(L.T("T3 Code を起動できません"));
        var stderrTask = proc.StandardError.ReadToEndAsync();
        try
        {
            // `t3 usage limits` emits its single-line JSON snapshot in ~300 ms, then can linger waiting for
            // the runtime handle to drain. Return as soon as the JSON object line arrives and stop the child off the UI thread.
            while (await proc.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                var trimmed = line.TrimStart();
                if (!trimmed.StartsWith("{")) continue;
                using var doc = JsonDocument.Parse(trimmed);
                var readings = Parse(doc.RootElement, DateTimeOffset.UtcNow);
                if (readings.Count > 0) SaveCache(readings);
                return readings;
            }
        }
        finally
        {
            if (!proc.HasExited) await Task.Run(() => proc.KillTree());
        }

        string stderr = "";
        try { stderr = await stderrTask; } catch { }
        if (stderr.Contains("running T3 Code server", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("Start t3", StringComparison.OrdinalIgnoreCase))
            throw new IOException(L.T("T3 Code を起動してください"));
        throw new IOException(L.T("T3 Code から残量を取得できません"));
    }

    // Keeps previously fetched taskbar providers visible (grayed out) if they temporarily disappear from T3's snapshot.
    internal static List<Reading> MergeWithPinned(IReadOnlyList<Reading> fresh, IReadOnlyList<Reading> previous, Preferences prefs,
        string? shownTop = null, string? shownBottom = null)
    {
        var merged = new List<Reading>(fresh);
        foreach (var pinned in new[] { prefs.TaskbarTop, prefs.TaskbarBottom, shownTop, shownBottom })
        {
            if (string.IsNullOrWhiteSpace(pinned)) continue;
            if (merged.Any(r => r.Provider.Equals(pinned, StringComparison.OrdinalIgnoreCase))) continue;
            var prior = previous.FirstOrDefault(r => r.Provider.Equals(pinned, StringComparison.OrdinalIgnoreCase) && r.Quotas.Count > 0);
            if (prior != null) merged.Add(prior with { Error = L.T("T3 Code から残量を取得できません") });
        }
        return merged;
    }

    internal static List<Reading> Parse(JsonElement root, DateTimeOffset fallbackTime)
    {
        if (root.ValueKind != JsonValueKind.Object) return [];
        var readAt = TryReadTime(root, "readAt") ?? fallbackTime;
        var raw = new List<(string Name, Reading Reading)>();

        if (root.TryGetProperty("accounts", out var accounts) && accounts.ValueKind == JsonValueKind.Array)
        {
            foreach (var account in accounts.EnumerateArray())
            {
                if (account.ValueKind != JsonValueKind.Object) continue;
                var driver = TryReadString(account, "driver") ?? "";
                var name = ResolveProviderName(driver, TryReadString(account, "displayName"));
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!account.TryGetProperty("limits", out var limits) || limits.ValueKind != JsonValueKind.Object) continue;
                var checkedAt = TryReadTime(limits, "checkedAt") ?? readAt;
                var quotas = ParseWindows(driver, limits);
                if (quotas.Count == 0) continue;
                var source = SanitizeLabel(TryReadString(account, "sourceLabel")) ?? L.T("T3 Code経由");
                raw.Add((name, new Reading(name, quotas, checkedAt, Source: source)));
            }
        }

        if (root.TryGetProperty("quotaSources", out var sources) && sources.ValueKind == JsonValueKind.Array)
        {
            foreach (var src in sources.EnumerateArray())
            {
                if (src.ValueKind != JsonValueKind.Object) continue;
                var srcLabel = SanitizeLabel(TryReadString(src, "label")) ?? L.T("T3 Code経由");
                var checkedAt = TryReadTime(src, "checkedAt") ?? readAt;
                if (!src.TryGetProperty("accounts", out var srcAccounts) || srcAccounts.ValueKind != JsonValueKind.Array) continue;
                foreach (var account in srcAccounts.EnumerateArray())
                {
                    if (account.ValueKind != JsonValueKind.Object) continue;
                    var driver = TryReadString(account, "driver") ?? "";
                    var candidate = TryReadString(account, "displayName") ?? TryReadString(account, "label") ?? TryReadString(account, "id");
                    var name = ResolveProviderName(driver, candidate, srcLabel);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var quotas = ParseWindows(driver, account);
                    if (quotas.Count == 0) continue;
                    raw.Add((name, new Reading(name, quotas, checkedAt, Source: srcLabel)));
                }
            }
        }

        // Disambiguate multiple accounts sharing the same provider display name without exposing emails.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Reading>(raw.Count);
        foreach (var (name, reading) in raw)
        {
            counts.TryGetValue(name, out var seen);
            counts[name] = seen + 1;
            var uniqueName = seen == 0 ? name : $"{name} ({seen + 1})";
            result.Add(uniqueName == reading.Provider ? reading : reading with { Provider = uniqueName });
        }
        return result;
    }

    internal static bool ContainsPiUltra(IEnumerable<Reading> readings) =>
        readings.Any(r =>
            r.Provider.Equals(PiGoogleUltraUsage.ProviderName, StringComparison.OrdinalIgnoreCase) ||
            r.Provider.Equals("Pi", StringComparison.OrdinalIgnoreCase) ||
            r.Provider.StartsWith("Pi (", StringComparison.OrdinalIgnoreCase));

    // Rejects any label containing '@' so email-based auth filenames never leak into UI, cache, or diagnostics.
    private static string? SanitizeLabel(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is { Length: > 0 } && !trimmed.Contains("@", StringComparison.Ordinal) ? trimmed : null;
    }

    private static string ResolveProviderName(string driver, string? displayName, string? fallback = null)
    {
        if (SanitizeLabel(displayName) is { Length: > 0 } clean) return clean;
        var byDriver = driver switch
        {
            "codex" => "Codex",
            "claudeAgent" => "Claude",
            "antigravity" => "Antigravity",
            "cursor" => "Cursor",
            "pi" => "Pi",
            "githubCopilot" => "Copilot",
            "opencode" => "OpenCode",
            "muse" => "Muse Code",
            "kiro" => "Kiro",
            _ => SanitizeLabel(driver)
        };
        return byDriver ?? SanitizeLabel(fallback) ?? "";
    }

    private static List<Quota> ParseWindows(string driver, JsonElement container)
    {
        if (!container.TryGetProperty("windows", out var windows) || windows.ValueKind != JsonValueKind.Array) return [];
        var parsed = new List<(string Id, Quota Quota, int Index)>();
        int index = 0;
        foreach (var w in windows.EnumerateArray())
        {
            if (w.ValueKind != JsonValueKind.Object) continue;
            double? remaining = null;
            if (w.TryGetProperty("usedPercent", out var used) && used.ValueKind == JsonValueKind.Number && used.TryGetDouble(out var usedPct) && Compat.IsFinite(usedPct))
                remaining = Compat.Clamp(100 - usedPct, 0, 100);
            else if (w.TryGetProperty("remainingPercent", out var rem) && rem.ValueKind == JsonValueKind.Number && rem.TryGetDouble(out var remPct) && Compat.IsFinite(remPct))
                remaining = Compat.Clamp(remPct, 0, 100);
            if (remaining == null) continue;

            var id = SanitizeLabel(TryReadString(w, "id")) ?? "";
            var rawKind = TryReadString(w, "kind") ?? "";
            var rawLabel = SanitizeLabel(TryReadString(w, "label")) ?? id;
            double durationMins = w.TryGetProperty("windowDurationMins", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var m) && Compat.IsFinite(m) ? m : 0;
            var reset = TryReadTime(w, "resetsAt");

            var kind = ClassifyKind(rawKind, durationMins, id);
            bool secondary = IsSecondaryWindow(driver, id);
            var label = FormatWindowLabel(driver, id, rawLabel, kind, durationMins);
            parsed.Add((id, new Quota(label, remaining.Value, reset, kind, secondary), index++));
        }

        // Cursor / Grok Build reports identical `autoPercentUsed` and `totalPercentUsed` when `apiPercentUsed` is absent.
        if (driver.Equals("cursor", StringComparison.OrdinalIgnoreCase) &&
            !parsed.Any(x => x.Id.Equals("apiPercentUsed", StringComparison.OrdinalIgnoreCase)))
        {
            var auto = parsed.FirstOrDefault(x => x.Id.Equals("autoPercentUsed", StringComparison.OrdinalIgnoreCase));
            var total = parsed.FirstOrDefault(x => x.Id.Equals("totalPercentUsed", StringComparison.OrdinalIgnoreCase));
            if (auto.Quota != null && total.Quota != null &&
                Math.Abs(auto.Quota.Remaining - total.Quota.Remaining) < 0.01 &&
                auto.Quota.Reset == total.Quota.Reset)
            {
                parsed.RemoveAll(x => x.Id.Equals("autoPercentUsed", StringComparison.OrdinalIgnoreCase));
            }
        }

        return parsed
            .OrderBy(x => x.Quota.Secondary ? 1 : 0)
            .ThenBy(x => x.Quota.Kind switch
            {
                QuotaKind.FiveHour => 0,
                QuotaKind.Weekly => 1,
                QuotaKind.Monthly => 2,
                _ => 3
            })
            .ThenBy(x => x.Index)
            .Select(x => x.Quota)
            .ToList();
    }

    private static QuotaKind ClassifyKind(string rawKind, double durationMins, string id)
    {
        if (durationMins is > 0 and <= 360 || rawKind.Equals("session", StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase) || id.Equals("five_hour", StringComparison.OrdinalIgnoreCase))
            return QuotaKind.FiveHour;
        if (Math.Abs(durationMins - 10080) < 1 || rawKind.Equals("weekly", StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase) || id.StartsWith("seven_day", StringComparison.OrdinalIgnoreCase))
            return QuotaKind.Weekly;
        if (rawKind.Equals("monthly", StringComparison.OrdinalIgnoreCase))
            return QuotaKind.Monthly;
        return QuotaKind.Other;
    }

    private static bool IsSecondaryWindow(string driver, string id)
    {
        if (driver.Equals("antigravity", StringComparison.OrdinalIgnoreCase))
            return id.StartsWith("3p-", StringComparison.OrdinalIgnoreCase) ||
                   (!id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(id));
        if (driver.Equals("claudeAgent", StringComparison.OrdinalIgnoreCase))
            return id.StartsWith("seven_day_", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("monthly_spend", StringComparison.OrdinalIgnoreCase);
        if (driver.Equals("codex", StringComparison.OrdinalIgnoreCase))
            return !id.Equals("primary", StringComparison.OrdinalIgnoreCase) &&
                   !id.Equals("secondary", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static string FormatWindowLabel(string driver, string id, string rawLabel, QuotaKind kind, double durationMins)
    {
        if (driver.Equals("antigravity", StringComparison.OrdinalIgnoreCase))
        {
            if (id.Equals("gemini-5h", StringComparison.OrdinalIgnoreCase)) return "5時間";
            if (id.Equals("gemini-weekly", StringComparison.OrdinalIgnoreCase)) return "週間";
            if (id.Equals("3p-5h", StringComparison.OrdinalIgnoreCase)) return "Claude / GPT · 5時間";
            if (id.Equals("3p-weekly", StringComparison.OrdinalIgnoreCase)) return "Claude / GPT · 週間";
        }
        if (driver.Equals("claudeAgent", StringComparison.OrdinalIgnoreCase) &&
            id.StartsWith("seven_day_", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(rawLabel))
            return "週間 · " + rawLabel.Trim();
        if (driver.Equals("cursor", StringComparison.OrdinalIgnoreCase) &&
            id.Equals("totalPercentUsed", StringComparison.OrdinalIgnoreCase))
            return kind == QuotaKind.Weekly ? "週間" : "月間";

        if (rawLabel.Equals("Session", StringComparison.OrdinalIgnoreCase))
            return durationMins > 0 && Math.Abs(durationMins - 300) > 1 ? $"{durationMins / 60:0.#}時間" : "5時間";
        if (rawLabel.Equals("Weekly", StringComparison.OrdinalIgnoreCase)) return "週間";
        if (rawLabel.Equals("Monthly", StringComparison.OrdinalIgnoreCase)) return "月間";
        return string.IsNullOrWhiteSpace(rawLabel) ? (kind == QuotaKind.FiveHour ? "5時間" : kind == QuotaKind.Weekly ? "週間" : "月間") : rawLabel.Trim();
    }

    private static string? TryReadString(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset? TryReadTime(JsonElement obj, string property) =>
        TryReadString(obj, property) is { Length: > 0 } text &&
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
            ? dt : null;
}
