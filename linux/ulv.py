#!/usr/bin/env python3
"""Usage Limit Viewer for Linux: reads the AI usage limits and leaves them for the Plasma widget.

  ulv.py daemon        poll the services and write state.json (run by the systemd user service)
  ulv.py wait <mtime>  print state.json once its mtime differs from <mtime> (the widget calls this in a loop)
  ulv.py refresh       ask the running daemon to read every service now
  ulv.py set <key> <json>  change a display setting (order: list of services, fiveHourFirst: bool)
  ulv.py login claude  open "claude auth login" in a terminal
  ulv.py statusline    Claude Code's status line command: keeps the 5-hour and weekly limits Claude Code passes in
  ulv.py statusline-enable   point Claude Code's status line at "ulv.py statusline" (leaves an existing one alone)
  ulv.py diagnose      read every service once and print the result

The same services and the same reading rules as the Windows app (Codex, Antigravity CLI, Claude Code, Grok Build CLI).
Sign-in tokens are only sent to the service they belong to and are never written to state.json or the log.
"""
import fcntl
import json
import os
import select
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

VERSION = "2.1.0"
HOME = os.path.expanduser("~")
DATA = os.path.join(os.environ.get("XDG_DATA_HOME") or os.path.join(HOME, ".local", "share"), "usage-limit-viewer")
STATE = os.path.join(DATA, "state.json")
PIDFILE = os.path.join(DATA, "daemon.pid")
LOCKFILE = os.path.join(DATA, "daemon.lock")
CLAUDE_CACHE = os.path.join(DATA, "claude-usage-cache.json")
PI_ULTRA_CACHE = os.path.join(DATA, "pi-google-ultra-cache.json")
# What Claude Code passed to its status line (rate_limits), so no API call is needed while Claude Code is in use.
SNAPSHOT = os.path.join(DATA, "claude-code-usage.json")
SNAPSHOT_FRESH = 300        # status line numbers that changed within this are used as is, without asking the API
SNAPSHOT_USABLE = 600       # an older one still stands in while the API is refusing us
# Display settings (card order, "5-hour%(weekly%)" or the reverse); the taskbar part reads them with the state.
SETTINGS = os.path.join(os.environ.get("XDG_CONFIG_HOME") or os.path.join(HOME, ".config"), "usage-limit-viewer", "settings.json")
SETTING_KEYS = {"order": list, "fiveHourFirst": bool}
PROVIDERS = ["Codex", "Antigravity", "Claude Code", "Grok", "Google AI Ultra"]
# Codex and Claude every minute; Pi Google AI Ultra every 2 minutes; agy and grok start a CLI, so every 3 minutes.
INTERVALS = {"Codex": 60, "Claude Code": 60, "Google AI Ultra": 120, "Antigravity": 180, "Grok": 180}


class LoginRequired(Exception):
    pass


def now():
    return time.time()


def which(name, extra=()):
    for p in extra:
        if os.path.isfile(p) and os.access(p, os.X_OK):
            return p
    return shutil.which(name, path=os.environ.get("PATH", "") + os.pathsep + os.path.join(HOME, ".local", "bin"))


def iso_epoch(text):
    if not isinstance(text, str) or not text:
        return None
    try:
        return datetime.fromisoformat(text.replace("Z", "+00:00")).timestamp()
    except ValueError:
        return None


def clamp(v):
    return max(0.0, min(100.0, v))


# ── JSON-RPC over a CLI's stdio ────────────────────────────

class Rpc:
    def __init__(self, argv, cwd=None):
        self.p = subprocess.Popen(argv, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                  cwd=cwd, start_new_session=True)
        self.buf = b""

    def send(self, obj):
        self.p.stdin.write((json.dumps(obj) + "\n").encode())
        self.p.stdin.flush()

    def read(self, rid, deadline):
        fd = self.p.stdout.fileno()
        while True:
            while b"\n" in self.buf:
                line, self.buf = self.buf.split(b"\n", 1)
                line = line.strip()
                if not line.startswith(b"{"):
                    continue   # log lines
                try:
                    msg = json.loads(line)
                except ValueError:
                    continue
                if isinstance(msg, dict) and msg.get("id") == rid:
                    return msg
            left = deadline - now()
            if left <= 0:
                raise TimeoutError
            r, _, _ = select.select([fd], [], [], left)
            if not r:
                raise TimeoutError
            chunk = os.read(fd, 65536)
            if not chunk:
                raise EOFError
            self.buf += chunk

    def close(self):
        if self.p.poll() is None:
            try:
                os.killpg(self.p.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
        self.p.wait()


# ── Codex ───────────────────────────────────────────────────

# The ChatGPT desktop app (deb) bundles the Codex CLI; it is not on PATH.
CODEX_DESKTOP = ["/usr/lib/chatgpt/resources/codex", "/opt/ChatGPT/resources/codex"]


def find_codex():
    """(path, bundled with the desktop app) — a codex on PATH first, then the one inside the ChatGPT desktop app."""
    exe = which("codex", [os.path.join(HOME, ".local", "bin", "codex")])
    if exe:
        return exe, False
    for p in CODEX_DESKTOP:
        if os.path.isfile(p) and os.access(p, os.X_OK):
            return p, True
    return None, False


def codex():
    exe, desktop = find_codex()
    if not exe:
        raise RuntimeError("Codexをインストールしてログインしてください")
    rpc = Rpc([exe, "app-server"])
    deadline = now() + 25
    try:
        rpc.send({"id": 1, "method": "initialize", "params": {"clientInfo": {"name": "usage-limit-viewer", "version": VERSION}}})
        if "error" in rpc.read(1, deadline):
            raise RuntimeError("Codexのログイン状態を確認してください")
        rpc.send({"method": "initialized", "params": {}})
        rpc.send({"id": 2, "method": "account/rateLimits/read"})
        msg = rpc.read(2, deadline)
    except (TimeoutError, EOFError, BrokenPipeError):
        raise RuntimeError("Codexとの接続が終了しました")
    finally:
        rpc.close()
    if "error" in msg:
        raise RuntimeError("Codexのログイン状態を確認してください")
    result = msg.get("result") or {}
    rows = []

    def bucket(b, prefix):
        if not isinstance(b, dict):
            return
        for key in ("primary", "secondary"):
            w = b.get(key)
            if not isinstance(w, dict) or not isinstance(w.get("usedPercent"), (int, float)):
                continue
            mins = w.get("windowDurationMins") or 0
            label = {300: "5時間", 10080: "週間"}.get(mins) or (f"{mins / 60:g}時間" if mins > 0 else key)
            reset = w.get("resetsAt") if isinstance(w.get("resetsAt"), (int, float)) else None
            rows.append({"label": prefix + label, "remaining": clamp(100 - w["usedPercent"]), "reset": reset})

    by_id = result.get("rateLimitsByLimitId")
    if isinstance(by_id, dict):
        for name, b in by_id.items():
            bucket(b, "" if name == "codex" else name + " · ")
    if not rows:
        bucket(result.get("rateLimits"), "")
    if not rows:
        raise RuntimeError("残量が返されませんでした")
    return {"quotas": rows, "source": "Codexアプリ経由" if desktop else "Codex CLI経由"}


# ── Antigravity (agy) ──────────────────────────────────────

agy_spends_quota = False


def antigravity():
    global agy_spends_quota
    if agy_spends_quota:
        raise RuntimeError("このagyでは /usage がモデル呼び出しになるため、残量取得を停止しています")
    exe = which("agy", [os.path.join(HOME, ".local", "share", "agy", "bin", "agy"), os.path.join(HOME, ".agy", "bin", "agy")])
    if not exe:
        raise RuntimeError("agyが見つかりません")
    try:
        out = subprocess.run([exe, "-p", "/usage", "--output-format", "json"], stdin=subprocess.DEVNULL,
                             capture_output=True, timeout=30, cwd=DATA, start_new_session=True)
    except subprocess.TimeoutExpired:
        raise RuntimeError("agyの残量取得に失敗しました。ログイン状態を確認してください")
    if out.returncode != 0:
        raise RuntimeError("agyの残量取得に失敗しました。ログイン状態を確認してください")
    try:
        root = json.loads(out.stdout)
    except ValueError:
        raise RuntimeError("agyから残量応答が返されませんでした")
    usage = root.get("usage") if isinstance(root, dict) else None
    # A reply that spent tokens without a "command" result means agy sent "/usage" to the model as a prompt.
    if isinstance(root, dict) and "command" not in root and isinstance(usage, dict) and (usage.get("total_tokens") or 0) > 0:
        agy_spends_quota = True
        raise RuntimeError("このagyでは /usage がモデル呼び出しになるため、残量取得を停止しています")
    cmd = root.get("command") if isinstance(root, dict) else None
    if root.get("status") != "SUCCESS" or not isinstance(cmd, dict) or cmd.get("name") != "usage":
        raise RuntimeError("agyから残量応答が返されませんでした")
    rows = {}
    for group in (cmd.get("data") or {}).get("groups") or []:
        for b in group.get("buckets") or []:
            f = b.get("remaining_fraction")
            if isinstance(f, (int, float)) and 0 <= f <= 1:
                rows[b.get("id")] = {"label": b.get("id"), "remaining": f * 100, "reset": iso_epoch(b.get("reset_time"))}
    if not rows:
        raise RuntimeError("agyの残量応答が空でした")
    items = list(rows.values())
    group_order = {}

    def agy_window(label):
        low = (label or "").lower()
        for suffix, rank in (("five_hour", 0), ("five-hour", 0), ("5hr", 0), ("5h", 0),
                             ("seven_day", 1), ("seven-day", 1), ("weekly", 1), ("7d", 1)):
            if low == suffix:
                return "", rank
            if len(low) > len(suffix) + 1 and low.endswith(suffix) and low[-len(suffix) - 1] in ("-", "_"):
                return low[:-len(suffix) - 1], rank
        return low, 2

    for item in items:
        g, _ = agy_window(item["label"])
        group_order.setdefault(g, len(group_order))
    items.sort(key=lambda item: (0 if agy_window(item["label"])[0] == "gemini" else 1,
                                 group_order[agy_window(item["label"])[0]],
                                 agy_window(item["label"])[1]))
    return {"quotas": items, "source": "agy CLI経由"}


# ── Claude Code ────────────────────────────────────────────

CREDENTIALS = os.path.join(HOME, ".claude", ".credentials.json")
claude_retry_after = 0.0
claude_backoff = 0.0        # grows 2, 4, 8 ... 30 minutes while the API keeps answering 429
API_INTERVAL = 175          # the usage API rate-limits polling every minute; ask about every 3 minutes


def read_token():
    try:
        with open(CREDENTIALS) as f:
            o = json.load(f).get("claudeAiOauth")
    except (OSError, ValueError, AttributeError):
        return None
    if not isinstance(o, dict) or not isinstance(o.get("accessToken"), str):
        return None
    exp = o.get("expiresAt")
    return {"access": o["accessToken"], "refresh": o.get("refreshToken"),
            "expires": exp / 1000 if isinstance(exp, (int, float)) else float("inf")}


def http(method, url, headers=None, body=None, timeout=15):
    req = urllib.request.Request(url, method=method, headers=headers or {},
                                 data=json.dumps(body).encode() if body is not None else None)
    if body is not None:
        req.add_header("Content-Type", "application/json")
    # Cloudflare refuses urllib's own User-Agent (error 1010).
    if not req.has_header("User-agent"):
        req.add_header("User-Agent", "UsageLimitViewer/" + VERSION)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, r.read(), r.headers
    except urllib.error.HTTPError as e:
        return e.code, e.read(), e.headers


def claude_usage(access):
    return http("GET", "https://api.anthropic.com/api/oauth/usage",
                {"Authorization": "Bearer " + access, "anthropic-beta": "oauth-2025-04-20",
                 "User-Agent": "UsageLimitViewer/" + VERSION})


def claude_parse(root):
    rows = []
    for key, label in (("five_hour", "5時間"), ("seven_day", "週間"), ("seven_day_opus", "週間 · Opus"), ("seven_day_sonnet", "週間 · Sonnet")):
        w = root.get(key) if isinstance(root, dict) else None
        if not isinstance(w, dict) or not isinstance(w.get("utilization"), (int, float)) or w["utilization"] < 0:
            continue
        reset = iso_epoch(w.get("resets_at"))
        if reset is not None and reset <= now():
            continue
        # Model-specific weekly windows without a reset time are placeholders for unused models.
        if reset is None and key.startswith("seven_day_"):
            continue
        rows.append({"label": label, "remaining": clamp(100 - w["utilization"]), "reset": reset})
    # Limits that apply to one model only, e.g. Fable: a cap inside the weekly limit ("週間 · Fable"). Using that model
    # counts toward both the weekly limit and its own cap.
    for lim in (root.get("limits") if isinstance(root, dict) else None) or []:
        if not isinstance(lim, dict) or not str(lim.get("kind", "")).endswith("_scoped"):
            continue
        window = {"weekly": "週間", "five_hour": "5時間"}.get(lim.get("group"))
        model = ((lim.get("scope") or {}).get("model") or {}).get("display_name")
        if not window or not model or not isinstance(lim.get("percent"), (int, float)):
            continue
        label = f"{window} · {model}"
        reset = iso_epoch(lim.get("resets_at"))
        if (reset is not None and reset <= now()) or any(r["label"] == label for r in rows):
            continue
        rows.append({"label": label, "remaining": clamp(100 - lim["percent"]), "reset": reset})
    return rows


SCOPED_REFRESH = 600        # while the status line feeds us, still ask the API this often for the per-model limits
SCOPED_USABLE = 1800        # per-model limits from the API are shown alongside the status line up to this age


def scoped_rows():
    """Per-model limits ("週間 · Fable" ...) from the last API answer; the status line does not carry them."""
    try:
        with open(CLAUDE_CACHE) as f:
            cache = json.load(f)
        if now() - cache["captured_at"] < SCOPED_USABLE:
            return [r for r in claude_parse(cache["usage"]) if " · " in r["label"]]
    except (OSError, ValueError, KeyError, TypeError):
        pass
    return []


def snapshot_reading():
    """The limits Claude Code last passed to its status line: (rows, captured_at), or None."""
    try:
        with open(SNAPSHOT) as f:
            snap = json.load(f)
        captured = float(snap["captured_at"])
        limits = snap["rate_limits"]
    except (OSError, ValueError, KeyError, TypeError):
        return None
    rows = []
    for key, label in (("five_hour", "5時間"), ("seven_day", "週間")):
        w = limits.get(key) if isinstance(limits, dict) else None
        if not isinstance(w, dict) or not isinstance(w.get("used_percentage"), (int, float)):
            continue
        reset = w.get("resets_at") if isinstance(w.get("resets_at"), (int, float)) else None
        if reset is not None and reset <= now():
            continue   # that window has started over since; the number no longer holds
        rows.append({"label": label, "remaining": clamp(100 - w["used_percentage"]), "reset": reset})
    return (rows, captured) if rows else None


def claude(force=False):
    snap = snapshot_reading()
    if snap and now() - snap[1] < SNAPSHOT_FRESH:
        # The status line has the 5-hour and weekly limits; ask the API now and then for the per-model ones.
        try:
            with open(CLAUDE_CACHE) as f:
                age = now() - json.load(f)["captured_at"]
        except (OSError, ValueError, KeyError, TypeError):
            age = float("inf")
        if age > SCOPED_REFRESH:
            try:
                claude_api()
            except (RuntimeError, LoginRequired, OSError, ValueError):
                pass
        return {"quotas": snap[0] + scoped_rows(), "source": "Claude Code（statusLine）経由", "updated": snap[1]}
    try:
        return claude_api(force)
    except RuntimeError:
        if snap and now() - snap[1] < SNAPSHOT_USABLE:
            return {"quotas": snap[0] + scoped_rows(), "source": "Claude Code（statusLine）経由", "updated": snap[1]}
        raise


def claude_api(force=False):
    global claude_retry_after, claude_backoff
    try:
        with open(CLAUDE_CACHE) as f:
            cache = json.load(f)
        if now() - cache["captured_at"] < (30 if force else API_INTERVAL):
            return {"quotas": claude_parse(cache["usage"]), "source": "Claude Code CLI経由", "updated": cache["captured_at"]}
    except (OSError, ValueError, KeyError, TypeError):
        pass
    if now() < claude_retry_after:
        raise RuntimeError("Claudeの使用状況の取得を一時的に控えています")
    token = read_token()
    if not token or not token["access"]:
        raise LoginRequired
    # Only the CLI renews its sign-in. Refresh tokens are single-use, and renewing here without the CLI's lock can
    # collide with it and end the sign-in. An expired token just means the CLI has been idle: wait for its next use.
    if token["expires"] <= now():
        if not token["refresh"]:
            raise LoginRequired
        raise RuntimeError("Claude Code を使うと更新を再開します")
    status, data, headers = claude_usage(token["access"])
    if status == 401:
        latest = read_token()   # the CLI may have rotated it meanwhile
        if latest and latest["access"] and latest["access"] != token["access"]:
            status, data, headers = claude_usage(latest["access"])
    if status == 429:
        # Retry-After often says 0; asking again right away only keeps the limit going, so wait longer each time.
        try:
            told = float(headers.get("Retry-After") or 0)
        except ValueError:
            told = 0
        claude_backoff = min(1800.0, max(120.0, claude_backoff * 2))
        claude_retry_after = now() + max(told, claude_backoff)
        raise RuntimeError("Claudeの使用状況の取得を一時的に控えています")
    if status in (401, 403):
        raise LoginRequired
    if status != 200:
        raise RuntimeError("Claudeの使用状況を取得できません")
    claude_backoff = 0.0
    usage = json.loads(data)
    rows = claude_parse(usage)
    if not rows:
        raise RuntimeError("Claude Codeの残量は利用できません")
    with open(CLAUDE_CACHE, "w") as f:
        json.dump({"captured_at": now(), "usage": usage}, f)
    return {"quotas": rows, "source": "Claude Code CLI経由"}


# ── Grok ───────────────────────────────────────────────────

def grok():
    exe = which("grok", [os.path.join(HOME, ".grok", "bin", "grok")])
    if not exe:
        raise RuntimeError("Grok CLIが見つかりません")
    rpc = Rpc([exe, "agent", "stdio"])
    deadline = now() + 15
    try:
        rpc.send({"jsonrpc": "2.0", "id": 1, "method": "initialize",
                  "params": {"protocolVersion": 1, "clientCapabilities": {}, "clientInfo": {"name": "UsageLimitViewer", "version": VERSION}}})
        # The CLI loads its sign-in for a second or two after starting; ask again in the same process before giving up.
        for attempt in range(8):
            rid = 2 + attempt
            rpc.send({"jsonrpc": "2.0", "id": rid, "method": "_x.ai/billing", "params": {}})
            msg = rpc.read(rid, deadline)
            err = msg.get("error")
            if not err:
                result = msg.get("result")
                break
            if err.get("code") == -32601:
                raise RuntimeError("Grok CLIを更新してください")
            pending = "credentials" in str(err.get("data") or "").lower()
            if (pending or err.get("code") == -32603) and attempt < 7:
                time.sleep(1)
                continue
            raise RuntimeError("Grok CLIで再ログインしてください（grok login）" if pending else "Grok CLIの利用状況を取得できません")
    except (TimeoutError, EOFError, BrokenPipeError):
        raise RuntimeError("Grok CLIとの接続が終了しました")
    finally:
        rpc.close()
    config = (result or {}).get("config") or {}
    period = config.get("currentPeriod") or {}
    used = config.get("creditUsagePercent")
    reset = iso_epoch(period.get("end"))
    if not isinstance(used, (int, float)) or used < 0 or period.get("type") != "USAGE_PERIOD_TYPE_WEEKLY" or not reset or reset <= now():
        raise RuntimeError("Grokの週次残量は利用できません")
    return {"quotas": [{"label": "週間", "remaining": clamp(100 - used), "reset": reset}], "source": "Grok CLI経由"}


# ── Pi (Google AI Ultra) ───────────────────────────────────

PI_ULTRA_URL = "https://generativelanguage.googleapis.com/v1alpha:getUsagePerUserQuota"
PI_ULTRA_INTERVAL = 120
pi_ultra_retry_after = 0.0


def pi_auth_path():
    agent_dir = (os.environ.get("PI_CODING_AGENT_DIR") or "").strip()
    return os.path.join(agent_dir or os.path.join(HOME, ".pi", "agent"), "auth.json")


def read_pi_ultra_token():
    try:
        with open(pi_auth_path()) as f:
            d = json.load(f)
        oauth = d.get("google-ai-ultra")
        if not isinstance(oauth, dict):
            return None
        if isinstance(oauth.get("type"), str) and oauth.get("type") != "oauth":
            return None
        access = oauth.get("access")
        if not isinstance(access, str):
            return None
        expires = oauth.get("expires")
        refresh = oauth.get("refresh") if isinstance(oauth.get("refresh"), str) else None
        return {"access": access, "refresh": refresh, "expires": expires / 1000 if isinstance(expires, (int, float)) else float("inf")}
    except (OSError, ValueError, AttributeError):
        return None


def pi_ultra_parse(usage):
    if not isinstance(usage, dict):
        return [], None
    rem = usage.get("remainingPercentage")
    if isinstance(rem, bool) or not isinstance(rem, (int, float)):
        return [], None
    remaining = clamp(float(rem))
    reset = iso_epoch(usage.get("resetTime"))
    detail = None
    if remaining < 100 and isinstance(usage.get("modelUsages"), list):
        shares = []
        for item in usage["modelUsages"]:
            if not isinstance(item, dict):
                continue
            model = item.get("modelId")
            used = item.get("usedPercentage")
            if isinstance(model, str) and model.strip() and not isinstance(used, bool) and isinstance(used, (int, float)):
                v = clamp(float(used))
                if v > 0:
                    shares.append((model.strip(), v))
        if shares:
            shares.sort(key=lambda pair: -pair[1])
            detail = "内訳: " + " · ".join(f"{m} {v:g}%" for m, v in shares)
    return [{"label": "月間", "remaining": remaining, "reset": reset}], detail


def pi_ultra_usage(access):
    req = urllib.request.Request(PI_ULTRA_URL, headers={
        "Authorization": f"Bearer {access}", "Accept": "application/json", "User-Agent": f"UsageLimitViewer/{VERSION}",
    })
    try:
        with urllib.request.urlopen(req, timeout=15) as r:
            return r.status, r.read().decode(), r.headers
    except urllib.error.HTTPError as e:
        return e.code, "", e.headers


def pi_google_ultra(force=False):
    global pi_ultra_retry_after
    try:
        with open(PI_ULTRA_CACHE) as f:
            cache = json.load(f)
        if now() - cache["captured_at"] < (15 if force else PI_ULTRA_INTERVAL):
            rows, detail = pi_ultra_parse(cache["usage"])
            if rows:
                return {"quotas": rows, "source": "Pi経由", "updated": cache["captured_at"], "detail": detail}
    except (OSError, ValueError, KeyError, TypeError):
        pass
    if now() < pi_ultra_retry_after:
        raise RuntimeError("Google AI Ultra の使用状況の取得を一時的に控えています")
    token = read_pi_ultra_token()
    if not token:
        raise RuntimeError("Pi の Google AI Ultra が未ログインです")
    if not token["access"]:
        raise RuntimeError("Pi で再ログインしてください（/login google-ai-ultra）")
    if token["expires"] <= now():
        if not token["refresh"]:
            raise RuntimeError("Pi で再ログインしてください（/login google-ai-ultra）")
        raise RuntimeError("Pi を使うと更新を再開します")
    status, data, headers = pi_ultra_usage(token["access"])
    if status == 401:
        latest = read_pi_ultra_token()
        if latest and latest["access"] and latest["access"] != token["access"]:
            status, data, headers = pi_ultra_usage(latest["access"])
    if status == 429:
        try:
            told = float(headers.get("Retry-After") or 0)
        except ValueError:
            told = 0
        pi_ultra_retry_after = now() + max(told, 120.0)
        raise RuntimeError("Google AI Ultra の使用状況の取得を一時的に控えています")
    if status in (401, 403):
        raise RuntimeError("Pi で再ログインしてください（/login google-ai-ultra）")
    if status != 200:
        raise RuntimeError("Google AI Ultra の使用状況を取得できません")
    usage = json.loads(data)
    rows, detail = pi_ultra_parse(usage)
    if not rows:
        raise RuntimeError("Google AI Ultra の残量は利用できません")
    os.makedirs(DATA, exist_ok=True)
    with open(PI_ULTRA_CACHE, "w") as f:
        json.dump({"captured_at": now(), "usage": usage}, f)
    return {"quotas": rows, "source": "Pi経由", "detail": detail}


READERS = {"Codex": codex, "Antigravity": antigravity, "Claude Code": claude, "Grok": grok, "Google AI Ultra": pi_google_ultra}
INSTALLED = {"Codex": lambda: bool(find_codex()[0]), "Claude Code": lambda: os.path.exists(CREDENTIALS) or bool(which("claude")),
             "Antigravity": lambda: bool(which("agy")), "Grok": lambda: bool(which("grok", [os.path.join(HOME, ".grok", "bin", "grok")])),
             "Google AI Ultra": lambda: read_pi_ultra_token() is not None}


def read_one(name, force=False):
    """One service's reading. On failure the last values stay (the widget grays them) with the reason."""
    try:
        r = READERS[name](force) if name in ("Claude Code", "Google AI Ultra") else READERS[name]()
        return {"quotas": r["quotas"], "updated": r.get("updated", now()), "source": r["source"], "detail": r.get("detail"), "error": None, "needsLogin": False}
    except LoginRequired:
        return {"error": "Claude Code のログインが切れています", "needsLogin": True}
    except Exception as e:  # noqa: BLE001 — one service failing never stops the others
        msg = str(e) if isinstance(e, RuntimeError) else f"{name}の残量を取得できません"
        return {"error": msg, "needsLogin": False}


# ── state.json ─────────────────────────────────────────────

def load_state():
    try:
        with open(STATE) as f:
            s = json.load(f)
        if isinstance(s.get("providers"), dict):
            return s
    except (OSError, ValueError, AttributeError):
        pass
    return {"version": VERSION, "providers": {}}


def save_state(state):
    os.makedirs(DATA, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=DATA, prefix=".state.", suffix=".tmp")
    with os.fdopen(fd, "w") as f:
        json.dump(state, f, ensure_ascii=False)
    os.replace(tmp, STATE)


def notify(title, body):
    try:
        subprocess.Popen(["notify-send", "-a", "Usage Limit Viewer", "-i", "dialog-warning", title, body],
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except OSError:
        pass


def daemon():
    os.makedirs(DATA, exist_ok=True)
    lock = open(LOCKFILE, "w")
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        print("already running", file=sys.stderr)
        return 1
    with open(PIDFILE, "w") as f:
        f.write(str(os.getpid()))
    wake = threading.Event()
    forced = {"on": False}

    def on_refresh(*_):
        forced["on"] = True
        wake.set()
    signal.signal(signal.SIGUSR1, on_refresh)
    claude_now = {"on": False}

    def on_statusline(*_):
        claude_now["on"] = True
        wake.set()
    signal.signal(signal.SIGUSR2, on_statusline)
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))

    state = load_state()
    state["version"] = VERSION
    due = {p: 0.0 for p in PROVIDERS}
    while True:
        force = forced["on"]
        forced["on"] = False
        if force:
            due = {p: 0.0 for p in PROVIDERS}
        if claude_now["on"]:
            claude_now["on"] = False
            due["Claude Code"] = 0.0
        state["refreshing"] = True
        save_state(state)
        for name in PROVIDERS:
            if now() < due[name]:
                continue
            installed = INSTALLED[name]()
            prev = state["providers"].get(name, {})
            if not installed:
                state["providers"][name] = {"installed": False, "quotas": [], "updated": None,
                                            "error": READERS_MISSING[name], "needsLogin": False, "source": None}
            else:
                r = read_one(name, force)
                entry = dict(prev)
                entry.update(r)
                entry["installed"] = True
                entry.setdefault("quotas", [])
                if r["needsLogin"] and not prev.get("needsLogin"):
                    notify("Claude Code のログインが切れています", "使用状況の「ログイン」から、ログインし直してください。")
                state["providers"][name] = entry
            due[name] = now() + INTERVALS[name]
            state["updated"] = now()
            save_state(state)
        state["refreshing"] = False
        save_state(state)
        wake.wait(max(1.0, min(due.values()) - now()))
        wake.clear()


READERS_MISSING = {"Codex": "Codexをインストールしてログインしてください", "Antigravity": "agyが見つかりません",
                   "Claude Code": "Claude Code CLIをインストールしてログインしてください", "Grok": "Grok CLIが見つかりません",
                   "Google AI Ultra": "Pi の Google AI Ultra が未ログインです"}


def load_settings():
    try:
        with open(SETTINGS) as f:
            d = json.load(f)
        return {k: v for k, v in d.items() if k in SETTING_KEYS and isinstance(v, SETTING_KEYS[k])}
    except (OSError, ValueError, AttributeError):
        return {}


def set_setting(key, value):
    if key not in SETTING_KEYS:
        return 2
    v = json.loads(value)
    if not isinstance(v, SETTING_KEYS[key]):
        return 2
    d = load_settings()
    d[key] = v
    os.makedirs(os.path.dirname(SETTINGS), exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=os.path.dirname(SETTINGS), prefix=".settings.", suffix=".tmp")
    with os.fdopen(fd, "w") as f:
        json.dump(d, f, ensure_ascii=False)
    os.replace(tmp, SETTINGS)
    return 0


def mtime(path):
    try:
        return os.stat(path).st_mtime_ns
    except OSError:
        return 0


def wait(last):
    """Print state.json and the settings once either file changed from <last>. Gives up after 10 minutes so the caller re-asks."""
    end = now() + 600
    while True:
        m = mtime(STATE)
        key = f"{m}-{mtime(SETTINGS)}"
        if key != last or now() > end:
            s = load_state() if m else {"providers": {}, "missing": True}
            s["mtime"] = key
            s["settings"] = load_settings()
            print(json.dumps(s, ensure_ascii=False))
            return 0
        time.sleep(0.5)


def statusline():
    """Claude Code's status line command. Keeps rate_limits for the daemon and prints a short line."""
    try:
        session = json.load(sys.stdin)
    except ValueError:
        session = {}
    limits = session.get("rate_limits") if isinstance(session, dict) else None
    windows = {}
    for key in ("five_hour", "seven_day"):
        w = limits.get(key) if isinstance(limits, dict) else None
        if isinstance(w, dict) and isinstance(w.get("used_percentage"), (int, float)) and 0 <= w["used_percentage"] <= 100:
            e = {"used_percentage": w["used_percentage"]}
            if isinstance(w.get("resets_at"), (int, float)):
                e["resets_at"] = w["resets_at"]
            windows[key] = e
    if windows:
        try:
            with open(SNAPSHOT) as f:
                old = json.load(f)
        except (OSError, ValueError):
            old = {}
        # Only a change counts as news: the status line is also redrawn without a new answer from the model, and
        # re-stamping unchanged numbers then would pass old values off as current and keep the API from being asked.
        if old.get("rate_limits") != windows:
            os.makedirs(DATA, exist_ok=True)
            fd, tmp = tempfile.mkstemp(dir=DATA, prefix=".snapshot.", suffix=".tmp")
            with os.fdopen(fd, "w") as f:
                json.dump({"captured_at": now(), "rate_limits": windows}, f)
            os.replace(tmp, SNAPSHOT)
            try:
                with open(PIDFILE) as f:
                    os.kill(int(f.read().strip()), signal.SIGUSR2)
            except (OSError, ValueError):
                pass
    parts = [f"{label} {100 - windows[k]['used_percentage']:.0f}%" for k, label in (("five_hour", "5時間"), ("seven_day", "週間")) if k in windows]
    print("残り " + " · ".join(parts) if parts else "Claude Code")
    return 0


def statusline_enable():
    path = os.path.join(HOME, ".claude", "settings.json")
    command = f"python3 {os.path.join(HOME, '.local', 'lib', 'usage-limit-viewer', 'ulv.py')} statusline"
    try:
        with open(path) as f:
            settings = json.load(f)
    except FileNotFoundError:
        settings = {}
    current = settings.get("statusLine")
    if isinstance(current, dict) and current.get("command") == command:
        print("Claude Code の statusLine はすでに Usage Limit Viewer につながっています")
        return 0
    if current:
        print("Claude Code に別の statusLine があるため、変えていません。その statusLine から「" + command + "」に標準入力を渡してください")
        return 1
    if os.path.exists(path):
        shutil.copy2(path, path + ".usage-limit-viewer.bak")
    settings["statusLine"] = {"type": "command", "command": command}
    fd, tmp = tempfile.mkstemp(dir=os.path.dirname(path), prefix=".settings.", suffix=".tmp")
    with os.fdopen(fd, "w") as f:
        json.dump(settings, f, ensure_ascii=False, indent=2)
        f.write("\n")
    os.replace(tmp, path)
    print("Claude Code の statusLine を Usage Limit Viewer につなぎました（次の応答から残量が届きます）")
    return 0


def refresh():
    try:
        with open(PIDFILE) as f:
            os.kill(int(f.read().strip()), signal.SIGUSR1)
        return 0
    except (OSError, ValueError):
        subprocess.run(["systemctl", "--user", "restart", "usage-limit-viewer.service"])
        return 0


def login(service):
    if service != "claude":
        return 2
    cli = which("claude")
    if not cli:
        subprocess.Popen(["xdg-open", "https://code.claude.com/docs/en/setup"])
        return 0
    for term in (["konsole", "-e"], ["x-terminal-emulator", "-e"], ["gnome-terminal", "--"]):
        if shutil.which(term[0]):
            subprocess.Popen(term + [cli, "auth", "login"], start_new_session=True)
            return 0
    return 1


def diagnose():
    out = {}
    for name in PROVIDERS:
        out[name] = read_one(name, True) if INSTALLED[name]() else {"error": READERS_MISSING[name]}
    print(json.dumps(out, ensure_ascii=False, indent=2))
    return 0


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    cmd = argv[0]
    if cmd == "daemon":
        return daemon()
    if cmd == "wait":
        return wait(argv[1] if len(argv) > 1 else "")
    if cmd == "refresh":
        return refresh()
    if cmd == "set" and len(argv) == 3:
        return set_setting(argv[1], argv[2])
    if cmd == "statusline":
        return statusline()
    if cmd == "statusline-enable":
        return statusline_enable()
    if cmd == "login":
        return login(argv[1] if len(argv) > 1 else "")
    if cmd == "diagnose":
        os.makedirs(DATA, exist_ok=True)
        return diagnose()
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
