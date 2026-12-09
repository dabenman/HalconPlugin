"""Maintain v1-readable job contracts for the v0.2 task API."""
import json
from pathlib import Path
root = Path(__file__).resolve().parents[1] / "plugin/schemas"
job = json.loads((root / "job.schema.json").read_text(encoding="utf-8-sig"))
job["title"] = "HALCON Plugin job snapshot v2 (v1 compatible)"
p = job["properties"]
p["schema_version"] = {"enum": [1, 2]}
p["script_version_id"] = {"type": ["string", "null"]}
p["inputs"] = {"type": ["array", "null"], "items": {"type": "object",
 "required": ["name", "kind", "file", "sha256"],
 "properties": {"name": {"type": "string"}, "kind": {"enum": ["image", "file"]},
 "file": {"type": "string"}, "sha256": {"type": "string", "pattern": "^[a-f0-9]{64}$"}}}}
p["bindings"] = {"type": ["array", "null"], "items": {"type": "object",
 "required": ["name", "selection"], "properties": {"name": {"type": "string"},
 "selection": {"$ref": "#/$defs/roi"}}}}
p["outputs"]["items"]["properties"]["type"]["enum"].append("series") if "series" not in p["outputs"]["items"]["properties"]["type"]["enum"] else None
p["outputs"]["items"]["properties"]["overlay_on"] = {"type": ["string", "null"]}
r = job["$defs"]["roi"]["properties"]
r["role"] = {"type": "string"}
g = r["geometry"]
g["required"] = ["shape"]
g["properties"]["shape"]["enum"] = ["rectangle", "rotated_rectangle", "point", "line", "polygon"]
for key in ("half_width", "half_height"):
 g["properties"][key] = {"type": "number", "minimum": 0}
g["properties"]["points"] = {"type": ["array", "null"], "items": {"type": "object",
 "required": ["row", "column"], "properties": {"row": {"type": "number"}, "column": {"type": "number"}}}}
for file, data in (("job.schema.json", job),):
 (root / file).write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
result = json.loads((root / "result.schema.json").read_text(encoding="utf-8-sig"))
result["title"] = "HALCON Plugin result v2 (v1 compatible)"
(root / "result.schema.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
