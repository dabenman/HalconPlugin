"""Exercise installed v0.2 with real Codex turns in an ephemeral test chat."""
import argparse
import base64
import json
import os
from pathlib import Path
import queue
import subprocess
import threading
import time

class Host:
    def __init__(self, executable, folder):
        self.folder = folder
        self.log = (folder / "host.log").open("w", encoding="utf-8")
        self.proc = subprocess.Popen([executable, "app-server"], text=True, encoding="utf-8",
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=self.log,
            env={**os.environ, "HALCON_PLUGIN_DATA": str((folder / "data").resolve())})
        self.mail = queue.Queue()
        self.events = []
        self.serial = 0
        def read():
            for line in self.proc.stdout:
                try: self.mail.put(json.loads(line))
                except ValueError: pass
            self.mail.put({"method": "host/exited"})
        threading.Thread(target=read, daemon=True).start()

    def write(self, message):
        self.proc.stdin.write(json.dumps(message) + "\n")
        self.proc.stdin.flush()

    def next(self, timeout=180):
        event = self.mail.get(timeout=timeout)
        self.events.append(event)
        (self.folder / "events.json").write_text(json.dumps(self.events, ensure_ascii=False), encoding="utf-8")
        if event.get("method") == "host/exited":
            raise RuntimeError("Codex host exited")
        if "id" in event and "method" in event:
            method = event["method"]
            if method == "mcpServer/elicitation/request":
                schema = event["params"].get("requestedSchema", {})
                choice = schema.get("properties", {}).get("answer", {}).get("enum", ["HScript"])[0]
                self.write({"id": event["id"], "result": {"action": "accept", "content": {"answer": choice}, "_meta": None}})
            elif method == "item/tool/requestUserInput":
                answers = {q["id"]: {"answers": [q["options"][0]["label"]]}
                           for q in event["params"]["questions"]}
                self.write({"id": event["id"], "result": {"answers": answers}})
            elif "requestApproval" in method:
                self.write({"id": event["id"], "result": {"decision": "accept"}})
            else:
                self.write({"id": event["id"], "error": {"code": -32601, "message": "Not implemented by test client"}})
        return event

    def send(self, method, params):
        self.serial += 1
        ident = self.serial
        self.write({"id": ident, "method": method, "params": params})
        while True:
            event = self.next()
            if event.get("id") == ident and "method" not in event:
                if "error" in event: raise RuntimeError(event["error"])
                return event["result"]

    def tool(self, thread, name, args):
        value = self.send("mcpServer/tool/call",
            {"threadId": thread, "server": "halcon", "tool": name, "arguments": args})
        assert not value.get("isError"), value
        return value

    def turn(self, thread, text, image=None):
        start = len(self.events)
        inputs = [{"type": "text", "text": text, "text_elements": []}]
        if image: inputs.append({"type": "localImage", "path": str(image)})
        self.send("turn/start", {"threadId": thread, "input": inputs})
        deadline = time.monotonic() + 420
        while time.monotonic() < deadline:
            event = self.next(timeout=90)
            if event.get("method") == "turn/completed":
                turn = event["params"]["turn"]
                assert turn["status"] == "completed", turn
                current = self.events[start:]
                items = [e["params"]["item"] for e in current if e.get("method") == "item/completed"]
                print("Turn completed:", ", ".join(i.get("tool", i.get("type", "")) for i in items), flush=True)
                return items
        raise TimeoutError("Turn did not finish")

    def close(self):
        self.proc.stdin.close()
        try: self.proc.wait(timeout=8)
        except subprocess.TimeoutExpired:
            self.proc.terminate()
            self.proc.wait(timeout=8)
        self.log.close()

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--codex", default="codex")
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--image", type=Path, required=True)
    parser.add_argument("--package", type=Path, help="Verify the exact packaged server instead of the installed cache.")
    args = parser.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    host = Host(args.codex, args.evidence)
    def start_thread():
        params = {"cwd": str(Path.cwd()), "ephemeral": True,
                  "approvalPolicy": "on-request", "sandbox": "workspace-write"}
        if args.package:
            params["config"] = {"mcp_servers.halcon": {
                "command": "dotnet", "args": [str((args.package / "server/win-x64/HalconPlugin.Server.dll").resolve())],
                "cwd": str(args.package.resolve()), "env": {"HALCON_PLUGIN_DATA": str((args.evidence / "data").resolve())}}}
        return host.send("thread/start", params)["thread"]["id"]
    def tools(items):
        return [i.get("tool", "") for i in items if i.get("type") == "mcpToolCall"]
    try:
        host.send("initialize", {"clientInfo": {"name": "halcon-chat-acceptance", "version": "0.2.0"},
                                "capabilities": {"experimentalApi": True}})
        host.write({"method": "initialized"})
        question_thread = start_thread()
        env = host.tool(question_thread, "halcon_get_environment", {})["structuredContent"]
        assert all(e["available"] for e in env["engines"]), env
        sid = host.tool(question_thread, "halcon_create_session", {"name": "Chat image wire test"})["structuredContent"]["id"]
        iid = host.tool(question_thread, "halcon_import_image", {"sessionId": sid, "path": str(args.image.resolve())})["structuredContent"]["id"]
        preview = host.tool(question_thread, "halcon_view_image", {"sessionId": sid, "imageId": iid})
        encoded = next(c["data"] for c in preview["content"] if c["type"] == "image")
        assert base64.b64decode(encoded, validate=True).startswith(bytes([137,80,78,71,13,10,26,10]))
        # Test the actual Codex-to-MCP form request route; the test client supplies the answer.
        question = host.tool(question_thread, "halcon_ask_question",
             {"question": "驗證原生語言選擇題", "choices": ["HScript", "HDevelop"]})
        thread = start_thread()
        items = host.turn(thread, "請使用 HALCON Plugin。threshold 與 dyn_threshold 適合什麼影像條件？只問知識，不產生程式，請依本機版本文件解釋並附來源。")
        assert not any("create_session" in t or "save_script" in t or "run_script" in t for t in tools(items)), tools(items)
        knowledge = items
        items = host.turn(thread, "這張圖要檢查各物件的尺寸，哪些可以出貨？先看我提供的影像，還不清楚的地方請問我。", args.image.resolve())
        assert not any("save_script" in t or "run_script" in t for t in tools(items)), tools(items)
        incomplete = items
        items = host.turn(thread, "尺寸先用原圖像素；量測每個暗物件的軸向 bounding box 寬高及面積。全圖取灰階0到95（含95），連通後保留面積5000到10000。面積至少6000才合格；不做定位 matching。先給腳本檔，現在不要執行。")
        if not any("deliver_script" in t for t in tools(items)):
            items += host.turn(thread, "請用 HScript，現在只交付腳本檔，不執行。")
        assert any("deliver_script" in t for t in tools(items)), tools(items)
        assert not any("run_script" in t or "start_run" in t for t in tools(items)), tools(items)
        source_only = items
        items = host.turn(thread, "請在本機執行剛才的腳本。預期應有13個物件，其中9個面積合格；請檢查真實結果，在 Chat 呈現必要結果與實際腳本檔。")
        assert any("run_script" in t for t in tools(items)), tools(items)
        assert any("present_result" in t for t in tools(items)), tools(items)
        assert any("deliver_script" in t for t in tools(items)), tools(items)
        execution = items
        items = host.turn(thread, "我更正分割條件：灰階要嚴格小於95，95本身不納入，其餘不變。請修改並重跑，預期13個物件、9個合格。請在Chat顯示物件疊圖、數值摘要，以及這次實際執行的腳本檔。")
        assert any("save_script" in t for t in tools(items)), tools(items)
        assert any("run_script" in t for t in tools(items)), tools(items)
        assert any("present_result" in t for t in tools(items)), tools(items)
        assert any("deliver_script" in t for t in tools(items)), tools(items)
        evidence = {"thread": thread, "engines": env["engines"], "question": question,
            "knowledge_tools": tools(knowledge), "incomplete_tools": tools(incomplete),
            "source_only_tools": tools(source_only), "execution_tools": tools(execution), "revision_tools": tools(items),
            "final_messages": [i for i in source_only + execution + items if i.get("type") == "agentMessage"]}
        (args.evidence / "chat-acceptance.json").write_text(json.dumps(evidence, indent=2, ensure_ascii=False), encoding="utf-8")
        print("Real Codex Chat acceptance passed.", flush=True)
    finally:
        host.close()

if __name__ == "__main__":
    main()
