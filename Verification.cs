using System.Text.Json;

namespace UsageLimitViewer;

internal static class Verification
{
    internal static int Run()
    {
        var results = new List<string>();
        try
        {
            Check(!new Preferences().OpenDetailsOnHover, "Hover details defaults off", results);
            var display = new Preferences();
            Check(display.TaskbarTop == "Codex" && display.TaskbarBottom == "Antigravity", "Taskbar defaults to two providers", results);
            display.SelectTaskbarProvider(false, "Claude Code", persist: false);
            Check(display.TaskbarTop == "Codex" && display.TaskbarBottom == "Claude", "Legacy Claude Code name normalizes to Claude", results);
            display.SelectTaskbarProvider(true, "Claude", persist: false);
            Check(display.TaskbarTop == "Claude" && display.TaskbarBottom == "Codex", "Selecting the other row swaps providers", results);
            display.SelectTaskbarProvider(false, "Grok", persist: false);
            Check(display.TaskbarTop == "Claude" && display.TaskbarBottom == "Grok Build", "Legacy Grok name normalizes to Grok Build", results);
            display.SelectTaskbarProvider(false, "Copilot", persist: false);
            Check(display.TaskbarTop == "Claude" && display.TaskbarBottom == "Copilot", "Taskbar accepts arbitrary T3 providers", results);
            display.SelectTaskbarProvider(false, PiGoogleUltraUsage.ProviderName, persist: false);
            Check(display.TaskbarTop == "Claude" && display.TaskbarBottom == PiGoogleUltraUsage.ProviderName, "Taskbar row can show Google AI Ultra", results);

            var noon = new DateTimeOffset(2026, 9, 27, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 9, 27, 12, 0, 0)));
            Check(DetailsForm.FormatReset(noon.AddHours(4).AddMinutes(7), noon) == "今日 16:07 にリセット（あと4時間7分）", "Same-day reset shows today and time left", results);
            Check(DetailsForm.FormatReset(noon.AddHours(21), noon) == "明日 9:00 にリセット（あと21時間0分）", "Next-day reset shows tomorrow", results);
            Check(DetailsForm.FormatReset(noon.AddDays(6).AddHours(6), noon) == "10月3日(土) 18:00 にリセット（あと6日6時間）", "Later reset shows date and weekday", results);
            Check(DetailsForm.FormatReset(noon.AddHours(6).AddMilliseconds(-100), noon) == "今日 18:00 にリセット（あと6時間0分）", "Reset a moment before the hour shows the hour", results);
            Check(DetailsForm.FormatReset(noon.AddSeconds(20), noon) == "今日 12:00 にリセット（あと1分）", "Under a minute never shows zero", results);
            Check(DetailsForm.FormatReset(null, noon) == "リセット時刻不明" && DetailsForm.FormatReset(noon, noon) == "リセット時刻経過 · 更新待ち", "Reset missing and expired", results);
            Check(DetailsForm.ResetParts(noon.AddDays(6).AddHours(6), noon) == ("リセット 10月3日(土) 18:00", "あと6日6時間") &&
                DetailsForm.ResetParts(null, noon) == ("リセット時刻不明", null), "Reset line splits into date and time left", results);

            L.English = true;
            Check(DetailsForm.FormatReset(noon.AddDays(6).AddHours(6), noon) == "Resets Sat, Oct 3 18:00 (in 6d 6h)", "English reset date", results);
            Check(DetailsForm.FormatReset(noon.AddHours(4).AddMinutes(7), noon) == "Resets today 16:07 (in 4h 7m)", "English same-day reset", results);
            Check(L.F("取得 {age}", ("age", "09/22 03:00:00")) == "Fetched 09/22 03:00:00", "English timestamp", results);
            Check(L.QuotaLabel("週間") == "Weekly" && L.QuotaLabel("月間") == "Monthly" && L.T("使用状況を開く") == "Open usage" &&
                L.T("T3 Code経由") == "Via T3 Code" &&
                L.T("T3 Code を開く") == "Open T3 Code" &&
                L.T("Pi経由") == "Via Pi" &&
                L.T("ホバーで詳細を開く") == "Open details on hover", "English labels", results);
            L.English = false;

            using var t3Json = JsonDocument.Parse("""
                {
                  "readAt": "2026-12-30T07:37:28Z",
                  "cached": true,
                  "accounts": [
                    {
                      "id": "env:codex",
                      "driver": "codex",
                      "displayName": "Codex",
                      "email": "private@example.com",
                      "limits": {
                        "checkedAt": "2026-12-30T07:35:00Z",
                        "windows": [
                          { "id": "secondary", "kind": "weekly", "label": "Weekly", "usedPercent": 29, "resetsAt": "2027-01-06T04:43:17Z", "windowDurationMins": 10080, "remainingPercent": 71 },
                          { "id": "primary", "kind": "session", "label": "Session", "usedPercent": 22.5, "resetsAt": "2026-12-30T09:43:17Z", "windowDurationMins": 300, "remainingPercent": 78 }
                        ]
                      }
                    },
                    {
                      "id": "env:claude",
                      "driver": "claudeAgent",
                      "displayName": "Claude",
                      "email": "private@example.com",
                      "limits": {
                        "checkedAt": "2026-12-30T07:36:00Z",
                        "windows": [
                          { "id": "five_hour", "kind": "session", "label": "Session", "usedPercent": 12.5, "windowDurationMins": 300, "remainingPercent": 88 },
                          { "id": "seven_day", "kind": "weekly", "label": "Weekly", "usedPercent": 40, "resetsAt": "2027-01-02T09:00:00Z", "windowDurationMins": 10080, "remainingPercent": 60 },
                          { "id": "seven_day_fable", "kind": "weekly", "label": "Fable", "usedPercent": 5, "resetsAt": "2027-01-02T09:00:00Z", "windowDurationMins": 10080, "remainingPercent": 95 }
                        ]
                      }
                    },
                    {
                      "id": "env:grok",
                      "driver": "cursor",
                      "displayName": "Grok Build",
                      "email": "private@example.com",
                      "limits": {
                        "checkedAt": "2026-12-30T07:36:59Z",
                        "windows": [
                          { "id": "autoPercentUsed", "kind": "monthly", "label": "Cursor Models", "usedPercent": 15.5, "resetsAt": "2027-01-05T08:28:39Z", "windowDurationMins": 10080, "remainingPercent": 85 },
                          { "id": "totalPercentUsed", "kind": "monthly", "label": "Overall", "usedPercent": 15.5, "resetsAt": "2027-01-05T08:28:39Z", "windowDurationMins": 10080, "remainingPercent": 85 }
                        ]
                      }
                    },
                    {
                      "id": "env:agy",
                      "driver": "antigravity",
                      "displayName": "Antigravity",
                      "email": "private@example.com",
                      "limits": {
                        "checkedAt": "2026-12-30T07:36:58Z",
                        "windows": [
                          { "id": "3p-weekly", "kind": "weekly", "label": "Claude and GPT weekly", "usedPercent": 100, "windowDurationMins": 10080, "remainingPercent": 0 },
                          { "id": "gemini-weekly", "kind": "weekly", "label": "Weekly", "usedPercent": 42.8, "resetsAt": "2027-01-02T21:51:18Z", "windowDurationMins": 10080, "remainingPercent": 57 },
                          { "id": "gemini-5h", "kind": "session", "label": "Session", "usedPercent": 13.7, "resetsAt": "2026-12-30T09:52:38Z", "windowDurationMins": 300, "remainingPercent": 86 }
                        ]
                      }
                    },
                    {
                      "id": "env:hub-email",
                      "driver": "codex",
                      "displayName": "codex-user@example.com",
                      "sourceLabel": "hub@example.com",
                      "limits": {
                        "checkedAt": "2026-12-30T07:35:00Z",
                        "windows": [
                          { "id": "primary", "kind": "session", "label": "Session", "usedPercent": 10, "windowDurationMins": 300 }
                        ]
                      }
                    }
                  ],
                  "quotaSources": [
                    {
                      "id": "hub",
                      "label": "Team Hub",
                      "checkedAt": "2026-12-30T07:36:00Z",
                      "accounts": [
                        {
                          "id": "acc-1",
                          "label": "OpenCode",
                          "windows": [
                            { "id": "monthly", "kind": "monthly", "label": "Monthly", "usedPercent": 25 }
                          ]
                        }
                      ]
                    }
                  ]
                }
                """);
            var parsed = T3Usage.Parse(t3Json.RootElement, DateTimeOffset.UtcNow);
            Check(parsed.Count == 6, "T3 usage limits parses all accounts and quotaSources", results);
            var codex = parsed[0];
            Check(codex.Provider == "Codex" && codex.Quotas.Count == 2 &&
                codex.Updated == new DateTimeOffset(2026, 12, 30, 7, 35, 0, TimeSpan.Zero) &&
                codex.Quotas[0].Kind == QuotaKind.FiveHour && Math.Abs(codex.Quotas[0].Remaining - 77.5) < .001 &&
                codex.Quotas[1].Kind == QuotaKind.Weekly && codex.Quotas[1].Remaining == 71,
                "T3 Codex preserves checkedAt and fractional remaining in 5h-then-weekly order", results);
            var claude = parsed[1];
            Check(claude.Provider == "Claude" && claude.Quotas.Count == 3 &&
                claude.Quotas[0].Label == "5時間" && claude.Quotas[1].Label == "週間" &&
                claude.Quotas[2].Label == "週間 · Fable" && claude.Quotas[2].Secondary,
                "T3 Claude separates primary and model-scoped weekly limits", results);
            var grok = parsed[2];
            Check(grok.Provider == "Grok Build" && grok.Quotas.Count == 1 &&
                grok.Quotas[0].Label == "週間" && Math.Abs(grok.Quotas[0].Remaining - 84.5) < .001,
                "T3 Grok Build deduplicates identical auto/total weekly bars", results);
            var agy = parsed[3];
            Check(agy.Provider == "Antigravity" && agy.Quotas.Count == 3 &&
                agy.Quotas[0].Label == "5時間" && !agy.Quotas[0].Secondary &&
                agy.Quotas[1].Label == "週間" && !agy.Quotas[1].Secondary &&
                agy.Quotas[2].Label == "Claude / GPT · 週間" && agy.Quotas[2].Secondary,
                "T3 Antigravity orders Gemini primary limits before 3p secondary limits", results);
            Check(parsed[4].Provider == "Codex (2)" && parsed[4].Source == L.T("T3 Code経由"),
                "Email-like displayName and sourceLabel fall back to driver/default without leaking email", results);
            Check(parsed[5].Provider == "OpenCode" && parsed[5].Source == "Team Hub" && parsed[5].Quotas[0].Remaining == 75,
                "T3 quotaSources accounts are parsed from id/label/windows shape", results);
            Check(!JsonSerializer.Serialize(parsed).Contains("@", StringComparison.Ordinal),
                "Email addresses from T3 JSON never enter readings or cache", results);

            var secondaryZero = new Reading("Codex", [new("週間", 80, null, QuotaKind.Weekly), new("credit", 0, null, QuotaKind.Other, Secondary: true)], DateTimeOffset.UtcNow);
            Check(secondaryZero.Compact == "80%", "Compact prefers primary windows over secondary windows", results);

            var pinnedPrefs = new Preferences { TaskbarTop = "Codex", TaskbarBottom = "Antigravity" };
            var merged = T3Usage.MergeWithPinned([codex, claude], [codex, agy], pinnedPrefs);
            var keptAgy = merged.FirstOrDefault(r => r.Provider == "Antigravity");
            Check(keptAgy != null && keptAgy.Stale && keptAgy.Quotas.Count == agy.Quotas.Count,
                "Missing pinned taskbar provider stays visible as stale instead of shifting to another service", results);
            var mergedActive = T3Usage.MergeWithPinned([grok], [claude, grok], pinnedPrefs, "Claude", "Grok Build");
            Check(mergedActive.Any(r => r.Provider == "Claude" && r.Stale),
                "Active taskbar provider stays visible as stale even when prefs still hold default names", results);
            using var nullWindowJson = JsonDocument.Parse("""{"accounts":[{"driver":"codex","displayName":"Codex","limits":{"windows":[{"id":"primary","label":"mail@example.com","usedPercent":null,"windowDurationMins":null},{"id":"secondary","kind":"weekly","label":"Weekly","usedPercent":20}]}}]}""");
            var nullWindowParsed = T3Usage.Parse(nullWindowJson.RootElement, DateTimeOffset.UtcNow);
            Check(nullWindowParsed.Count == 1 && nullWindowParsed[0].Quotas.Count == 1 && nullWindowParsed[0].Quotas[0].Remaining == 80,
                "Null numeric fields in T3 windows are skipped safely without failing the whole snapshot", results);

            var staleReading = codex with { Updated = DateTimeOffset.UtcNow.AddHours(-7) };
            var freshReading = codex with { Updated = DateTimeOffset.UtcNow };
            Check(staleReading.Stale && !freshReading.Stale && (freshReading with { Error = "offline" }).Stale,
                "Stale and failed refresh state", results);

            using var piUltraData = JsonDocument.Parse("""{"remainingPercentage":37.6,"resetTime":"2027-01-01T08:00:00Z","modelUsages":[{"modelId":"gemini-4-neon","usedPercentage":34.5},{"modelId":"gemini-4-carbon","usedPercentage":65.5}]}""");
            var piUltra = PiGoogleUltraUsage.Parse(piUltraData.RootElement, DateTimeOffset.UtcNow);
            Check(piUltra.Provider == PiGoogleUltraUsage.ProviderName && piUltra.Quotas.Count == 1 &&
                piUltra.Quotas[0].Label == "月間" && piUltra.Quotas[0].Kind == QuotaKind.Monthly &&
                Math.Abs(piUltra.Quotas[0].Remaining - 37.6) < .001 &&
                piUltra.Quotas[0].Reset?.UtcDateTime == new DateTime(2027, 1, 1, 8, 0, 0) &&
                piUltra.Detail == "内訳: gemini-4-carbon 65.5% · gemini-4-neon 34.5%" && piUltra.Error == null,
                "Pi Google AI Ultra monthly allowance and model shares parse cleanly", results);
            using var piUltraFull = JsonDocument.Parse("""{"remainingPercentage":100,"resetTime":"2027-01-01T08:00:00Z","modelUsages":[{"modelId":"gemini-4-carbon","usedPercentage":100}]}""");
            var piFull = PiGoogleUltraUsage.Parse(piUltraFull.RootElement, DateTimeOffset.UtcNow);
            Check(piFull.Quotas.Count == 1 && piFull.Quotas[0].Remaining == 100 && piFull.Detail == null,
                "Pi Google AI Ultra hides model shares when unused", results);
            using var piUltraZero = JsonDocument.Parse("""{"remainingPercentage":0,"resetTime":"2027-01-01T08:00:00Z"}""");
            var piZero = PiGoogleUltraUsage.Parse(piUltraZero.RootElement, DateTimeOffset.UtcNow);
            Check(piZero.Quotas.Count == 1 && piZero.Quotas[0].Remaining == 0 && piZero.Error == null,
                "Pi Google AI Ultra explicit zero remaining is kept", results);
            using var piUltraMissing = JsonDocument.Parse("""{"resetTime":"2027-01-01T08:00:00Z"}""");
            Check(PiGoogleUltraUsage.Parse(piUltraMissing.RootElement, DateTimeOffset.UtcNow).Quotas.Count == 0,
                "Missing Pi Google AI Ultra percentage never becomes zero", results);
            Check(PiGoogleUltraUsage.ParseToken("""{"google-ai-ultra":{"type":"oauth","access":"tok","refresh":"ref","expires":2000}}""") is { Access: "tok", Refresh: "ref" } piTok &&
                piTok.Expires == DateTimeOffset.FromUnixTimeMilliseconds(2000),
                "Pi Google AI Ultra OAuth token is read from auth.json", results);
            Check(PiGoogleUltraUsage.ParseToken("""{"google-ai-ultra":{"type":"api_key","access":"tok"}}""") == null &&
                PiGoogleUltraUsage.ParseToken("not json") == null &&
                PiGoogleUltraUsage.ParseToken("""{"other":{}}""") == null,
                "Non-OAuth or invalid Pi auth entries are ignored", results);
            Check(T3Usage.ContainsPiUltra([piUltra]) && !T3Usage.ContainsPiUltra([codex, claude, new Reading("Claude Ultra", [], null)]),
                "Pi Ultra deduplication detects native Pi entries without false-matching other Ultra names", results);

            var area = new Rectangle(0, 0, 1920, 1040);
            var anchor = new Rectangle(1700, 1045, 24, 24);
            var compact = TrayPresentation.Above(anchor, new Size(344, 54), area);
            var expanded = TrayPresentation.Above(anchor, new Size(460, 610), area);
            Check(compact.Y + 54 == expanded.Y + 610 && compact.Y + 54 < anchor.Top, "Tray anchored expansion", results);
            Check(TrayPresentation.Above(new Rectangle(1900, 1045, 24, 24), new Size(460, 610), area).X == 1460, "Right edge containment", results);
            Check(TrayPresentation.Above(new Rectangle(500, 0, 24, 24), new Size(460, 610), new Rectangle(0, 40, 1920, 1040)).Y >= 40, "Top taskbar containment", results);

            var order = new Preferences();
            order.SelectTaskbarProvider(true, "Claude", persist: false);
            order.SelectTaskbarProvider(false, "Grok Build", persist: false);
            var sorted = DetailsForm.OrderedReadings(order, [codex, agy, claude, grok]).Select(r => r.Provider).ToArray();
            Check(sorted.SequenceEqual(["Claude", "Grok Build", "Codex", "Antigravity"]), "Details list starts with taskbar providers", results);

            Check(new Preferences().FiveHourFirst && ClockTextRenderer.TaskbarValue(new Reading("Claude", [new("5時間", 20.4, null, QuotaKind.FiveHour), new("週間", 79.6, null, QuotaKind.Weekly)], DateTimeOffset.UtcNow)) == "20%(80%)",
                "Taskbar shows 5-hour (weekly) by default", results);
            ClockTextRenderer.FiveHourFirst = false;
            Check(ClockTextRenderer.TaskbarValue(new Reading("Claude", [new("5時間", 20.4, null, QuotaKind.FiveHour), new("週間", 79.6, null, QuotaKind.Weekly)], DateTimeOffset.UtcNow)) == "80%(20%)",
                "Taskbar order can be switched to weekly (5-hour)", results);
            ClockTextRenderer.FiveHourFirst = true;
            Check(ClockTextRenderer.TaskbarValue(agy) == "86%(57%)",
                "Antigravity taskbar uses primary Gemini 5h/weekly and ignores 3p secondary", results);
            ClockTextRenderer.FiveHourFirst = false;
            Check(ClockTextRenderer.TaskbarValue(agy) == "57%(86%)",
                "Antigravity taskbar order switches to weekly (5-hour)", results);
            ClockTextRenderer.FiveHourFirst = true;
            Check(ClockTextRenderer.TaskbarValue(grok) == "84.5%",
                "Services without both windows keep a single taskbar value", results);
            Check(ClockTextRenderer.TaskbarName("Claude Code") == "Claude" && ClockTextRenderer.TaskbarName("Grok Build") == "Grok" &&
                ClockTextRenderer.TaskbarName("Codex") == "Codex" && ClockTextRenderer.TaskbarName(PiGoogleUltraUsage.ProviderName) == "AI Ultra",
                "Taskbar shortens long provider names", results);

            Check(StartupShortcut.IsApprovedByWindows(null) && StartupShortcut.IsApprovedByWindows([2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]) &&
                StartupShortcut.IsApprovedByWindows([6]) && !StartupShortcut.IsApprovedByWindows([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]) &&
                !StartupShortcut.IsApprovedByWindows([1]), "Windows startup switch is read from StartupApproved", results);
            Check(Updater.Newer("v3.0.0", new Version(2, 0, 5)) == new Version(3, 0, 0) && Updater.Newer("v3.0.0", new Version(3, 0, 0)) == null &&
                Updater.Newer("2.0.5", new Version(3, 0, 0)) == null && Updater.Newer("nightly", new Version(3, 0, 0)) == null,
                "Only a newer release tag is offered as an update", results);
            var tip = TooltipText.For(TooltipText.Title, TooltipText.Status(new Reading("Codex", [new("5時間", 41, null, QuotaKind.FiveHour), new("週間", 71, null, QuotaKind.Weekly)], DateTimeOffset.UtcNow)), L.T("クリックで詳細"));
            Check(tip.Length <= TooltipText.Limit && tip.StartsWith("Usage Limit Viewer ") && tip.Split('\n').Length == 3, "Tray tooltip has three short lines", results);
            Check(TooltipText.For("Usage Limit Viewer 3.0.0", new string('a', 30), new string('b', 30)).Split('\n').Length == 2, "Tooltip drops its last line to fit", results);

            var t3Root = Path.Combine(Path.GetTempPath(), "ulv-t3-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cli = Path.Combine(t3Root, "bin", "t3.cmd");
                Directory.CreateDirectory(Path.GetDirectoryName(cli)!);
                File.WriteAllText(cli, "@echo off");
                var missing = Path.Combine(t3Root, "none");
                var quotedPath = $"\"C:\\Invalid<Dir>\";\"{Path.GetDirectoryName(cli)}\"";
                Check(T3Usage.FindCli($"\"{t3Root}\"", missing) == cli &&
                    T3Usage.FindCli(missing, quotedPath) == cli &&
                    T3Usage.FindCli(missing, "\"C:\\Bad|Path\";" + missing) == null,
                    "T3 CLI handles quoted and invalid PATH or T3CODE_HOME entries safely", results);
            }
            finally { Directory.Delete(t3Root, true); }

            results.Add("All tests passed.");
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "test-results.txt"), results);
            return 0;
        }
        catch (Exception ex)
        {
            results.Add(ex.ToString());
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "test-results.txt"), results);
            return 1;
        }
    }

    private static void Check(bool value, string name, List<string> results)
    {
        if (!value) throw new Exception(name);
        results.Add("PASS " + name);
    }

    internal static int Render(bool live = false)
    {
        var prefs = new Preferences();
        using var f = new DetailsForm(prefs);
        List<Reading> list = live
            ? Task.Run(() => T3Usage.ReadLive(CancellationToken.None)).GetAwaiter().GetResult()
            : [
                new("Codex", [new("5時間", 72, DateTimeOffset.UtcNow.AddHours(2), QuotaKind.FiveHour), new("週間", 43, DateTimeOffset.UtcNow.AddDays(3), QuotaKind.Weekly)], DateTimeOffset.UtcNow, Source: L.T("T3 Code経由")),
                new("Antigravity", [new("5時間", 86, DateTimeOffset.UtcNow.AddHours(3), QuotaKind.FiveHour), new("週間", 57, DateTimeOffset.UtcNow.AddDays(4), QuotaKind.Weekly)], DateTimeOffset.UtcNow, Source: L.T("T3 Code経由")),
                new("Claude", [new("5時間", 41, DateTimeOffset.UtcNow.AddHours(3), QuotaKind.FiveHour), new("週間", 71, DateTimeOffset.UtcNow.AddDays(5), QuotaKind.Weekly)], DateTimeOffset.UtcNow, Source: L.T("T3 Code経由")),
                new("Grok Build", [new("週間", 85, DateTimeOffset.UtcNow.AddDays(4), QuotaKind.Weekly)], DateTimeOffset.UtcNow, Source: L.T("T3 Code経由")),
            ];
        f.UpdateReadings(list, false);
        f.Show(); Application.DoEvents();
        using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, f.ClientRectangle); bmp.Save(Path.Combine(AppContext.BaseDirectory, "preview-expanded.png")); }
        if (list.Count >= 2)
        {
            using var hover = ClockTextRenderer.Render(192, 72, 144, list[0], list[1], true);
            hover.Save(Path.Combine(AppContext.BaseDirectory, "preview-hover.png"));
        }
        f.Hide();
        return 0;
    }
}
