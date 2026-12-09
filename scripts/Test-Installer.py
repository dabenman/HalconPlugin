"""Reproduce and regress Windows plugin replacement while a cached MCP server runs."""
import hashlib
import json
import os
from pathlib import Path
import queue
import shutil
import subprocess
import threading
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
NATIVE_PWSH = r"C:\Program Files\PowerShell\7\pwsh.exe"


def main():
    folder = ROOT / ".scratch" / ("installer-test-" + uuid.uuid4().hex)
    market = folder / "marketplace"
    source = market / "halcon-plugin"
    shutil.copytree(ROOT / "dist/marketplace/halcon-plugin", source)
    config = market / ".agents/plugins/marketplace.json"
    config.parent.mkdir(parents=True)
    config.write_text(json.dumps({"name": "halcon-local", "plugins": [{"name": "halcon-plugin",
        "source": {"source": "local", "path": "./halcon-plugin"}}]}), encoding="utf-8")
    env = {**os.environ, "CODEX_HOME": str(folder / "home"), "HALCON_PLUGIN_DATA": str(folder / "data")}
    (folder / "home").mkdir()
    children = []
    logs = []

    def run(args):
        result = subprocess.run(args, env=env, cwd=ROOT, capture_output=True, text=True,
                                encoding="utf-8", errors="replace", timeout=40)
        logs.append({"args": [str(a) for a in args], "exit_code": result.returncode,
                     "stdout": result.stdout, "stderr": result.stderr})
        (folder / "commands.json").write_text(json.dumps(logs, indent=2), encoding="utf-8")
        return result

    def start_server(root, data_name):
        log = (folder / (data_name + ".log")).open("w", encoding="utf-8")
        process = subprocess.Popen(["dotnet", str(root / "server/win-x64/HalconPlugin.Server.dll")],
            cwd=root, env={**env, "HALCON_PLUGIN_DATA": str(folder / data_name)},
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, text=True, encoding="utf-8")
        children.append((process, log))
        messages = queue.Queue()
        def read():
            for line in process.stdout:
                messages.put(json.loads(line))
        threading.Thread(target=read, daemon=True).start()
        process.stdin.write(json.dumps({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {
            "protocolVersion": "2025-11-25", "capabilities": {},
            "clientInfo": {"name": "installer-regression", "version": "1"}}}) + "\n")
        process.stdin.flush()
        assert messages.get(timeout=15).get("result"), "MCP server did not initialize"
        return process

    try:
        assert run(["codex", "plugin", "marketplace", "add", str(market)]).returncode == 0
        assert run(["codex", "plugin", "add", "halcon-plugin@halcon-local", "--json"]).returncode == 0
        cached = folder / "home/plugins/cache/halcon-local/halcon-plugin/0.2.0"
        cached_server = start_server(cached, "cached-data")
        other_server = start_server(source, "other-data")
        with (source / "README.zh-TW.md").open("a", encoding="utf-8") as document:
            document.write("\nInstaller replacement regression marker.\n")
        broken = run(["codex", "plugin", "add", "halcon-plugin@halcon-local", "--json"])
        assert broken.returncode != 0 and "failed to back up plugin cache entry" in broken.stderr, broken.stderr
        print("Reproduced exact cache backup error with a live cached MCP server.", flush=True)
        worker_log = (folder / "worker.log").open("w", encoding="utf-8")
        worker = subprocess.Popen(["dotnet", str(cached / "server/win-x64/worker/HalconPlugin.Worker.dll"),
            "pipe", "installer-regression-" + uuid.uuid4().hex], cwd=cached, env=env,
            stdout=subprocess.DEVNULL, stderr=worker_log)
        children.append((worker, worker_log))
        time.sleep(0.25)
        busy = run([NATIVE_PWSH, "-NoProfile", "-File", str(source / "install.ps1")])
        assert busy.returncode != 0 and "active HALCON worker" in busy.stdout + busy.stderr, busy.stdout + busy.stderr
        assert cached_server.poll() is None and other_server.poll() is None, "Busy installation stopped a server"
        worker.terminate()
        worker.wait(timeout=8)
        installed = run([NATIVE_PWSH, "-NoProfile", "-File", str(source / "install.ps1")])
        assert installed.returncode == 0, installed.stdout + installed.stderr
        cached_server.wait(timeout=5)
        assert other_server.poll() is None, "Unrelated server was stopped"
        digest = lambda path: hashlib.sha256(path.read_bytes()).hexdigest()
        assert digest(cached / "README.zh-TW.md") == digest(source / "README.zh-TW.md")
        replacement = start_server(cached, "replacement-data")
        repeated = run([NATIVE_PWSH, "-NoProfile", "-File", str(source / "install.ps1")])
        assert repeated.returncode == 0, repeated.stdout + repeated.stderr
        assert replacement.poll() is None and other_server.poll() is None, "A no-op install stopped a server"
        result = {"exact_error_reproduced": True, "locked_install_recovered": True,
                  "unrelated_server_preserved": True, "same_content_install_keeps_server": True,
                  "active_worker_blocks_update": True}
        output = ROOT / "TestResults/v0.2/installer-regression.json"
        output.write_text(json.dumps(result, indent=2), encoding="utf-8")
        print(json.dumps(result), flush=True)
    finally:
        for process, log in children:
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=8)
            log.close()


if __name__ == "__main__":
    main()
