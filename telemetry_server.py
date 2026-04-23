"""
Simple telemetry receiver for SEB keyboard/cursor data.
Listens on http://localhost:5000/telemetry
No external dependencies — uses only the standard library.
"""

import json
import sys
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer

HOST = "localhost"
PORT = 5000
PATH = "/telemetry"

# Counters per event type
stats: dict[str, int] = {}


def now() -> str:
    return datetime.now().strftime("%H:%M:%S.%f")[:-3]


def format_event(event: dict) -> str:
    kind = event.get("event", "unknown")
    ts   = event.get("timestamp", "")
    data = event.get("data", {})

    if kind == "key_press":
        key       = data.get("keyName", "?")
        key_code  = data.get("keyCode", "?")
        modifiers = data.get("modifiers", [])
        is_combo  = data.get("isCombo", False)

        if is_combo and modifiers:
            combo = "+".join(modifiers) + "+" + key
            return f"[KEY  ] {combo:30s}  (VK=0x{key_code:02X})  combo=yes"
        else:
            return f"[KEY  ] {key:30s}  (VK=0x{key_code:02X})"

    elif kind == "cursor_position":
        x = data.get("x", "?")
        y = data.get("y", "?")
        return f"[MOUSE] x={x:5},  y={y:5}"

    elif kind == "session_started":
        sid = data.get("sessionId", "?")
        return f"[START] sessionId={sid}"

    elif kind == "session_stopped":
        sid = data.get("sessionId", "?")
        return f"[STOP ] sessionId={sid}"

    elif kind == "session_changed":
        reason = data.get("reason", "?")
        return f"[SES  ] reason={reason}"

    elif kind == "cursor_config_changed":
        return "[CURSOR_CFG] cursor config changed"

    elif kind == "log":
        level   = data.get("level", "?")
        message = data.get("message", "")
        return f"[LOG  ] [{level:<5}] {message}"

    else:
        return f"[{kind.upper()[:6]}] {json.dumps(data, ensure_ascii=False)}"


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        if self.path != PATH:
            self.send_response(404)
            self.end_headers()
            return

        length = int(self.headers.get("Content-Length", 0))
        body   = self.rfile.read(length)

        try:
            event = json.loads(body)
        except json.JSONDecodeError as e:
            print(f"[{now()}] JSON parse error: {e}")
            print(f"           raw: {body[:200]}")
            self.send_response(400)
            self.end_headers()
            return

        kind = event.get("event", "unknown")
        stats[kind] = stats.get(kind, 0) + 1

        line = format_event(event)
        print(f"[{now()}] {line}")

        self.send_response(200)
        self.end_headers()

    # Silence default access log
    def log_message(self, format, *args):
        pass


def print_stats():
    if not stats:
        return
    print("\n--- Event totals ---")
    for kind, count in sorted(stats.items()):
        print(f"  {kind:<30} {count}")


def main():
    server = HTTPServer((HOST, PORT), Handler)
    print(f"Telemetry server listening on http://{HOST}:{PORT}{PATH}")
    print("Press Ctrl+C to stop.\n")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        print("\nStopping...")
    finally:
        server.server_close()
        print_stats()


if __name__ == "__main__":
    main()
