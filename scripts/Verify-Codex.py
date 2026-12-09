"""Verify the installed local plugin through Codex's own app-server protocol."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--codex", default="codex")
    parser.add_argument("--marketplace", type=Path, required=True)
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--data", type=Path)
    parser.add_argument("--package", type=Path, help="Verify this exact packaged MCP server while the installed cache is protected.")
    parser.add_argument("--attachment-events", type=Path,
                        help="Reuse a real Codex attachment session and load its user-confirmed golden fixture.")
    parser.add_argument("--stage-feedback", action="store_true")
    args = parser.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    env = {**os.environ, "HALCON_PLUGIN_DATA": str((args.data or args.evidence / "codex-data").resolve())}
    with (args.evidence / "codex-server.log").open("w", encoding="utf-8") as log:
        process = subprocess.Popen([args.codex, "app-server"], env=env, stdin=subprocess.PIPE,
                                   stdout=subprocess.PIPE, stderr=log, text=True, encoding="utf-8")
        next_id = 0

        def send(method, params=None, expect=True):
            nonlocal next_id
            next_id += 1
            message = {"method": method}
            if expect:
                message["id"] = next_id
            if params is not None:
                message["params"] = params
            process.stdin.write(json.dumps(message) + "\n")
            process.stdin.flush()
            if not expect:
                return
            for line in process.stdout:
                response = json.loads(line)
                if response.get("id") != next_id:
                    continue
                if "error" in response:
                    raise RuntimeError(f"{method}: {response['error']}")
                return response["result"]
            raise RuntimeError(f"Codex exited while handling {method}.")

        try:
            startup = send("initialize", {"clientInfo": {"name": "halcon-verification", "version": "1"},
                                         "capabilities": {"experimentalApi": True}})
            send("initialized", expect=False)
            plugin = send("plugin/read", {
                "marketplacePath": str((args.marketplace / ".agents/plugins/marketplace.json").resolve()),
                "pluginName": "halcon-plugin",
            })["plugin"]
            skills = [skill["name"] for skill in plugin.get("skills", [])]
            assert any(skill.split(":")[-1] == "halcon-development" for skill in skills), f"Codex skills: {skills}"
            params = {"cwd": str(Path.cwd()), "ephemeral": True}
            if args.package:
                params["config"] = {"mcp_servers.halcon": {"command": "dotnet",
                    "args": [str((args.package / "server/win-x64/HalconPlugin.Server.dll").resolve())],
                    "cwd": str(args.package.resolve()), "env": {"HALCON_PLUGIN_DATA": env["HALCON_PLUGIN_DATA"]}}}
            thread = send("thread/start", params)["thread"]["id"]
            inventory = send("mcpServerStatus/list", {"threadId": thread, "serverName": "halcon", "limit": 10})
            servers = [server for server in inventory.get("data", []) if server["name"] == "halcon"]
            assert len(servers) == 1, "Codex did not start the plugin's MCP server."
            tools = list(servers[0]["tools"])
            assert "halcon_get_environment" in tools, f"Codex did not load HALCON tools: {inventory}"
            result = send("mcpServer/tool/call", {"threadId": thread, "server": "halcon",
                                                "tool": "halcon_get_environment", "arguments": {}})
            engine = result["structuredContent"]["engines"]
            assert all(item["available"] for item in engine), engine
            ui = send("mcpServer/resource/read", {"threadId": thread, "server": "halcon",
                                                 "uri": "ui://halcon/workbench.html"})
            assert ui["contents"][0]["mimeType"] == "text/html;profile=mcp-app"
            workflow = send("mcpServer/tool/call", {"threadId": thread, "server": "halcon",
                                                  "tool": "halcon_read_knowledge",
                                                  "arguments": {"id": "halcon-development"}})["structuredContent"]
            assert "halcon_get_environment" in workflow["content"] and "source_unavailable" in workflow["content"]
            evidence = {"host": startup.get("userAgent"), "skills": skills, "tools": tools,
                        "verification_target": str(args.package.resolve()) if args.package else "installed plugin",
                        "workflow_sha256": workflow["sha256"],
                        "ui_resource": ui["contents"][0]["uri"], "engines": engine}
            (args.evidence / "codex-installation.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
            print(f"Loaded HALCON skill, {len(tools)} tools, both engines, and the workbench resource in Codex.")

            if args.attachment_events:
                fixture = json.loads(Path("tests/fixtures/clip-acceptance.json").read_text(encoding="utf-8"))
                events = [json.loads(line) for line in args.attachment_events.read_text(encoding="utf-8-sig").splitlines()]
                imported = next(event["item"] for event in events if event["type"] == "item.completed"
                                and event.get("item", {}).get("tool") == "halcon_import_image")
                sid = imported["arguments"]["sessionId"]

                def call(tool, values):
                    result = send("mcpServer/tool/call", {"threadId": thread, "server": "halcon",
                                                        "tool": tool, "arguments": values})
                    assert not result.get("isError"), result
                    return result

                state = call("halcon_get_session", {"sessionId": sid})["structuredContent"]
                image = state["images"][0]
                assert image["source"] == "attachment" and image["sha256"] == fixture["image_sha256"]
                opened = call("halcon_open_workbench", {"sessionId": sid})
                token = opened["_meta"]["view_token"]

                def ui(action, payload):
                    return call("halcon_ui_action", {"viewToken": token, "action": action,
                                                     "payload": payload})["structuredContent"]

                if not state["rois"]:
                    roi = ui("save_roi", {"image_id": image["id"], "name": "Golden-A",
                                          "role": "template", "geometry": fixture["golden"]})
                    ui("confirm", [{"id": roi["id"], "revision": roi["revision"]}])
                state = call("halcon_get_session", {"sessionId": sid})["structuredContent"]
                golden = next(roi for roi in state["rois"] if roi["code"] == "I1/R1")
                assert golden["confirmed"]
                (args.evidence / "codex-attachment-session.json").write_text(
                    json.dumps({"session_id": sid, "image": image, "golden": golden}, indent=2), encoding="utf-8")
                print("Read back the original Codex attachment and confirmed golden fixture.")
                if args.stage_feedback:
                    start = call("halcon_start_run", {
                        "sessionId": sid, "imageId": image["id"], "engine": "hscript", "kind": "matching",
                        "templates": [golden["code"]], "shape": {"minScore": 0.96, "darkThreshold": 95}
                    })["structuredContent"]
                    run_id = start["run_id"]
                    for _ in range(100):
                        run = call("halcon_get_run", {"sessionId": sid, "runId": run_id})["structuredContent"]
                        if run["result"]["state"] != "running":
                            break
                        time.sleep(0.1)
                    hits = run["result"]["data"]["detections"]
                    missing = next(point for point in fixture["expected"]
                                   if all(abs(point["row"] - hit["row"]) + abs(point["column"] - hit["column"]) > 10
                                          for hit in hits))
                    feedback = ui("feedback", {"run_id": run_id, "kind": "missed",
                                              "area": {**missing, "half_width": 15, "half_height": 15}})
                    (args.evidence / "codex-feedback-staged.json").write_text(
                        json.dumps({"missed_run_id": run_id, "count": len(hits), "feedback": feedback}, indent=2),
                        encoding="utf-8")
        finally:
            process.stdin.close()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.terminate()
                process.wait(timeout=10)


if __name__ == "__main__":
    main()

