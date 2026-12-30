using System.Text.Json;

namespace UsageLimitViewer;

internal enum QuotaKind { Other, FiveHour, Weekly, Monthly }

internal record Quota(string Label, double Remaining, DateTimeOffset? Reset, QuotaKind Kind = QuotaKind.Other, bool Secondary = false);

internal record Reading(string Provider, List<Quota> Quotas, DateTimeOffset? Updated, string? Error = null, string? Source = null, string? Detail = null)
{
    public bool Stale => Error != null || Updated == null || DateTimeOffset.UtcNow - Updated > TimeSpan.FromHours(6);
    public string Compact
    {
        get
        {
            if (Quotas.Count == 0) return "—";
            var primary = Quotas.Where(q => !q.Secondary).ToList();
            return $"{(primary.Count > 0 ? primary : Quotas).Min(q => q.Remaining):0.#}%";
        }
    }
}

internal sealed class Preferences
{
    public string Language { get; set; } = "ja";
    public bool Pinned { get; set; } = false;
    public bool OpenDetailsOnHover { get; set; } = false;
    public string TaskbarTop { get; set; } = "Codex";
    public string TaskbarBottom { get; set; } = "Antigravity";
    // true: "5-hour%(weekly%)"; false: "weekly%(5-hour%)".
    public bool FiveHourFirst { get; set; } = true;
    // Install new versions on their own (checked once a day); on by default.
    public bool AutoUpdate { get; set; } = true;
    // Card order in the usage popup after the reader dragged cards; empty keeps taskbar services first.
    public List<string> CardOrder { get; set; } = [];
    // Cache and diagnostics; settings themselves live in AppPaths.SettingsDirectory.
    public static string Folder => AppPaths.DataDirectory;
    private static string SettingsFile => Path.Combine(AppPaths.SettingsDirectory, "settings.json");

    public static Preferences Load()
    {
        try
        {
            var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsFile)) ?? new();
            value.TaskbarTop = NormalizeProviderName(value.TaskbarTop, "Codex");
            value.TaskbarBottom = NormalizeProviderName(value.TaskbarBottom, value.TaskbarTop == "Antigravity" ? "Codex" : "Antigravity");
            if (value.TaskbarBottom.Equals(value.TaskbarTop, StringComparison.OrdinalIgnoreCase))
                value.TaskbarBottom = value.TaskbarTop.Equals("Antigravity", StringComparison.OrdinalIgnoreCase) ? "Codex" : "Antigravity";
            value.CardOrder = (value.CardOrder ?? [])
                .Select(p => NormalizeProviderName(p, ""))
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return value;
        }
        catch { return new(); }
    }

    internal static string NormalizeProviderName(string? provider, string fallback)
    {
        if (provider?.Trim() is not { Length: > 0 } name) return fallback;
        return name switch
        {
            "Claude Code" => "Claude",
            "Grok" => "Grok Build",
            _ => name
        };
    }

    public void SelectTaskbarProvider(bool top, string provider, bool persist = true)
    {
        var normalized = NormalizeProviderName(provider, "");
        if (normalized.Length == 0) return;
        if (top)
        {
            if (TaskbarBottom.Equals(normalized, StringComparison.OrdinalIgnoreCase)) TaskbarBottom = TaskbarTop;
            TaskbarTop = normalized;
        }
        else
        {
            if (TaskbarTop.Equals(normalized, StringComparison.OrdinalIgnoreCase)) TaskbarTop = TaskbarBottom;
            TaskbarBottom = normalized;
        }
        if (persist) Save();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.SettingsDirectory);
        File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this));
    }
}
