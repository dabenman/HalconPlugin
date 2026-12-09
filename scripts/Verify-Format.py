"""Check format elicitation and explicit format changes through real Codex."""
import argparse
import importlib.util
import json
from pathlib import Path

spec = importlib.util.spec_from_file_location("chat_harness", Path(__file__).with_name("Verify-Chat.py"))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--package", type=Path, required=True)
    p.add_argument("--evidence", type=Path, required=True)
    p.add_argument("--image", type=Path, required=True)
    args = p.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    host = module.Host("codex", args.evidence)
    try:
        host.send("initialize", {"clientInfo": {"name": "halcon-format-acceptance", "version": "0.2.0"},
                                "capabilities": {"experimentalApi": True}})
        host.write({"method": "initialized"})
        thread = host.send("thread/start", {"cwd": str(Path.cwd()), "ephemeral": True,
            "approvalPolicy": "on-request", "sandbox": "workspace-write",
            "config": {"mcp_servers.halcon": {"command": "dotnet",
                "args": [str((args.package / "server/win-x64/HalconPlugin.Server.dll").resolve())],
                "cwd": str(args.package.resolve()), "env": {"HALCON_PLUGIN_DATA": str((args.evidence / "data").resolve())}}}})["thread"]["id"]
        items = host.turn(thread, "請使用 HALCON Plugin。我要讀取這張圖並計算整張圖的平均灰階，交付原生腳本檔即可，先不要執行。我還沒決定腳本格式。影像路徑：" + str(args.image.resolve()))
        names = [i.get("tool") for i in items]
        assert "halcon_choose_script_format" in names, names
        assert "halcon_save_script" in names and "halcon_deliver_script" in names, names
        assert "halcon_run_script" not in names and "halcon_start_run" not in names, names
        choices = [e for e in host.events if e.get("method") == "mcpServer/elicitation/request"]
        assert choices, "No native question reached Codex"
        source = next(i for i in items if i.get("tool") == "halcon_save_script" and i.get("result"))
        sid = source["arguments"]["sessionId"]
        task = host.tool(thread, "halcon_get_task", {"sessionId": sid})["structuredContent"]
        assert task["script_format"]["engine"] == "hscript", task
        assert task["script_format"]["source"] == "native_form", task
        assert task["scripts"][-1]["format"]["source"] == "native_form", task
        marker = len(host.events)
        revised = host.turn(thread, "請將同一份腳本改為 HDevelop，交付實際 .hdev 檔即可，仍然不要執行。這次格式已經指定，不用再問我。")
        assert not any(e.get("method") == "mcpServer/elicitation/request" for e in host.events[marker:])
        task = host.tool(thread, "halcon_get_task", {"sessionId": sid})["structuredContent"]
        assert task["script_format"]["engine"] == "hdev", task
        assert task["script_format"]["source"] == "chat", task
        assert len(task["scripts"]) >= 2 and not task["task"]["runs"], task
        (args.evidence / "format-acceptance.json").write_text(json.dumps({
            "native_choice": "hscript", "explicit_change": "hdev", "repeated_question": False,
            "scripts": task["scripts"], "execution": "not_executed",
            "final_messages": [i for i in items + revised if i.get("type") == "agentMessage"]
        }, indent=2, ensure_ascii=False), encoding="utf-8")
        print("Native format question and explicit format change passed.", flush=True)
    finally:
        host.close()

if __name__ == "__main__":
    main()
