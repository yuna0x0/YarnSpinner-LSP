"""Starts a language server executable and checks that it answers.

Usage: language-server-smoke-test.py <path to YarnLanguageServer>

Sends `initialize`, opens a small Yarn file, asks for its document symbols and
for completions inside an expression, and shuts the server down. Then starts
the server again and closes its input without a word, as a client that crashes
does, and checks that the process ends. Exits with a non-zero status if any
step fails.
"""

import json
import pathlib
import subprocess
import sys
import tempfile
import threading

TIMEOUT_SECONDS = 120

YARN_SOURCE = """title: Start
---
<<declare $count = 1>>
Count is {$count}.
<<jump End>>
===
title: End
---
Done.
===
"""


def ends_when_input_closes() -> bool:
    """Starts a server, closes its input and reports whether it ends."""
    server = subprocess.Popen(
        [sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE
    )
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {
        "processId": None, "rootUri": None, "capabilities": {},
    }}).encode()
    try:
        server.stdin.write(b"Content-Length: %d\r\n\r\n%s" % (len(body), body))
        server.stdin.flush()
        # Wait for the first line of the answer, so that the server is
        # running, and not still starting, when its input closes.
        server.stdout.readline()
        server.stdin.close()
        server.wait(timeout=30)
        return True
    except subprocess.TimeoutExpired:
        return False
    finally:
        server.kill()
        server.stdout.close()


def main() -> int:
    server = subprocess.Popen(
        [sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE
    )

    # Stop the server if it does not answer in time.
    watchdog = threading.Timer(TIMEOUT_SECONDS, server.kill)
    watchdog.start()

    def send(message: dict) -> None:
        body = json.dumps({"jsonrpc": "2.0", **message}).encode()
        server.stdin.write(b"Content-Length: %d\r\n\r\n%s" % (len(body), body))
        server.stdin.flush()

    def read() -> dict:
        length = 0
        while True:
            line = server.stdout.readline()
            if not line:
                raise RuntimeError("the server closed its output")
            if line.strip() == b"":
                break
            name, _, value = line.partition(b":")
            if name.strip().lower() == b"content-length":
                length = int(value)
        return json.loads(server.stdout.read(length))

    def request(request_id: int, method: str, params) -> dict:
        send({"id": request_id, "method": method, "params": params})
        while True:
            message = read()
            if "method" in message and "id" in message:
                # A request from the server. Answer it so that it can go on.
                send({"id": message["id"], "result": None})
            elif message.get("id") == request_id:
                if "error" in message:
                    raise RuntimeError(f"{method} failed: {message['error']}")
                return message["result"]

    try:
        with tempfile.TemporaryDirectory() as workspace:
            path = pathlib.Path(workspace).resolve() / "test.yarn"
            path.write_text(YARN_SOURCE, encoding="utf-8")
            root = path.parent.as_uri()

            result = request(1, "initialize", {
                "processId": None,
                "rootUri": root,
                "workspaceFolders": [{"uri": root, "name": "test"}],
                "capabilities": {},
            })
            print("server:", result.get("serverInfo"))
            if "capabilities" not in result:
                raise RuntimeError("initialize returned no capabilities")

            send({"method": "initialized", "params": {}})
            send({"method": "textDocument/didOpen", "params": {"textDocument": {
                "uri": path.as_uri(),
                "languageId": "yarnspinner",
                "version": 1,
                "text": YARN_SOURCE,
            }}})

            symbols = request(2, "textDocument/documentSymbol", {
                "textDocument": {"uri": path.as_uri()},
            })
            names = [symbol["name"] for symbol in symbols or []]
            print("document symbols:", names)
            if names != ["Start", "End"]:
                raise RuntimeError("expected the document symbols Start and End")

            # Inside the braces of line 4. The declared variable comes from
            # compiling the file, and `visited` from the list of built-in
            # functions that is embedded in the executable.
            completions = request(3, "textDocument/completion", {
                "textDocument": {"uri": path.as_uri()},
                "position": {"line": 3, "character": len("Count is {")},
            })
            if isinstance(completions, dict):
                completions = completions.get("items")
            labels = [item["label"] for item in completions or []]
            print("completions:", len(labels))
            for expected in ("$count", "visited"):
                if expected not in labels:
                    raise RuntimeError(f"expected the completion {expected}")

            request(4, "shutdown", None)
            send({"method": "exit"})
            server.wait(timeout=30)
    except Exception as error:  # pylint: disable=broad-except
        print("FAILED:", error)
        server.kill()
        return 1
    finally:
        watchdog.cancel()

    if not ends_when_input_closes():
        print("FAILED: the server kept running after its input was closed")
        return 1
    print("ends when its input closes: yes")

    print("OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
