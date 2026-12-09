"""Keep an isolated visual input open for manual desktop/browser acceptance."""
import json
import os
from pathlib import Path
import subprocess
import time

root = Path(__file__).resolve().parents[1]
data = root / ".scratch/live-input"
data.mkdir(parents=True, exist_ok=True)
log = (data / "server.log").open("w", encoding="utf-8")
proc = subprocess.Popen([str(root / "src/HalconPlugin.Server/bin/Debug/net10.0/HalconPlugin.Server.exe")],
    stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, text=True, encoding="utf-8",
    env={**os.environ, "HALCON_PLUGIN_DATA": str(data),
         "HALCON_PLUGIN_WORKER": str(root / "src/HalconPlugin.Worker/bin/Debug/net10.0/HalconPlugin.Worker.exe")})
serial = 0
def request(method, params):
    global serial
    serial += 1
    proc.stdin.write(json.dumps({"jsonrpc":"2.0","id":serial,"method":method,"params":params}) + "\n")
    proc.stdin.flush()
    for line in proc.stdout:
        reply = json.loads(line)
        if reply.get("id") == serial:
            if "error" in reply: raise RuntimeError(reply)
            return reply["result"]
def tool(name, args):
    result = request("tools/call", {"name":name,"arguments":args})
    assert not result.get("isError"), result
    return result["structuredContent"]
try:
    request("initialize", {"protocolVersion":"2025-11-25","capabilities":{},
                          "clientInfo":{"name":"Desktop visual acceptance","version":"0.2.0"}})
    proc.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
    proc.stdin.flush()
    sid = tool("halcon_create_session", {"name":"桌面單次選取驗證"})["id"]
    image = Path(os.environ["APPDATA"]) / "MVTec/HALCON-26.11-Progress-Steady/examples/images/clip.png"
    iid = tool("halcon_import_image", {"sessionId":sid,"path":str(image)})["id"]
    opened = tool("halcon_request_interaction", {"sessionId":sid,"question":"請標出這次要處理的範圍，完成後返回 Chat",
                 "imageIds":[iid],"operations":["rotated_rectangle","answer"]})
    (data / "view.json").write_text(json.dumps(opened, ensure_ascii=False), encoding="utf-8")
    print(opened["browser_url"], flush=True)
    request_id = opened["interaction"]["id"]
    for _ in range(600):
        time.sleep(1)
        answer = tool("halcon_get_interaction", {"sessionId":sid,"interactionId":request_id})
        if answer["state"] != "pending":
            (data / "answer.json").write_text(json.dumps(answer, ensure_ascii=False, indent=2), encoding="utf-8")
            # Leave the saved summary visible for inspection.
            time.sleep(45)
            break
finally:
    proc.stdin.close()
    try: proc.wait(timeout=8)
    except subprocess.TimeoutExpired:
        proc.terminate()
        proc.wait(timeout=8)
    log.close()
