"""Validate and replay real exported HALCON projects outside Codex/MCP."""
import argparse
import hashlib
import json
from pathlib import Path
import math
import subprocess
from zipfile import ZipFile

from jsonschema import Draft202012Validator


def validate(result, fixture, schema):
    schema.validate(result)
    assert result["state"] == "completed", result
    assert result["algorithm"] == "matched", result["algorithm"]
    detections = result["data"]["detections"]
    remaining = fixture["expected"].copy()
    assert len(detections) == len(remaining)
    maximum = 0.0
    for detection in detections:
        def distance(point):
            return math.hypot(point["row"] - detection["row"], point["column"] - detection["column"])
        reference = min(remaining, key=distance)
        error = distance(reference)
        assert error <= fixture["position_tolerance_pixels"], (detection["detection_id"], error)
        assert detection["contours"]
        remaining.remove(reference)
        maximum = max(maximum, error)
    return maximum


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("exports", nargs="+", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    root = Path(__file__).resolve().parent.parent
    def read(path):
        return json.loads(path.read_text(encoding="utf-8-sig"))
    fixture = read(root / "tests/fixtures/clip-acceptance.json")
    jobs = Draft202012Validator(read(root / "plugin/schemas/job.schema.json"))
    results = Draft202012Validator(read(root / "plugin/schemas/result.schema.json"))

    evidence = []
    for archive in args.exports:
        folder = args.output / f"standalone-{archive.stem}"
        folder.mkdir(exist_ok=True)
        with ZipFile(archive) as bundle:
            bundle.extractall(folder)
        manifest = folder / "project.json"
        job = read(manifest)
        jobs.validate(job)
        image = folder / job["image"]
        assert hashlib.sha256(image.read_bytes()).hexdigest() == fixture["image_sha256"]
        previous = validate(read(folder / "result.json"), fixture, results)
        subprocess.run([str((folder / "runner/HalconPlugin.Worker.exe").resolve()), "replay", str(manifest.resolve())],
                       stdout=subprocess.DEVNULL, check=True, timeout=90)
        error = validate(read(folder / "replay-result.json"), fixture, results)
        evidence.append({"engine": job["engine"], "run_id": job["id"], "source": job["image_info"]["source"],
                         "matches": len(fixture["expected"]), "original_max_error_px": previous,
                         "replay_max_error_px": error, "replay": "pass"})
    (args.output / "standalone-verification.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
    print(json.dumps(evidence, indent=2))


if __name__ == "__main__":
    main()

