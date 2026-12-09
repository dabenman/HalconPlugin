"""Derive reference positions from the human-confirmed silhouettes, without running matching."""
import argparse
from collections import deque
import hashlib
import json
from pathlib import Path

from PIL import Image


def silhouettes(image):
    width, height = image.size
    dark = bytearray(value < 95 for value in image.convert("L").get_flattened_data())
    for seed, foreground in enumerate(dark):
        if not foreground:
            continue
        queue = deque([seed])
        component = []
        dark[seed] = 0
        while queue:
            pixel = queue.popleft()
            component.append(pixel)
            row, column = divmod(pixel, width)
            for neighbor in (pixel - 1 if column else -1,
                             pixel + 1 if column < width - 1 else -1,
                             pixel - width if row else -1,
                             pixel + width if row < height - 1 else -1):
                if neighbor >= 0 and dark[neighbor]:
                    dark[neighbor] = 0
                    queue.append(neighbor)
        if 2000 <= len(component) <= 18000 and all(pixel % width >= 10 for pixel in component):
            yield {
                "row": sum(pixel // width for pixel in component) / len(component),
                "column": sum(pixel % width for pixel in component) / len(component),
            }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("image", type=Path)
    parser.add_argument("fixture", type=Path)
    args = parser.parse_args()
    with Image.open(args.image) as image:
        targets = sorted(silhouettes(image), key=lambda point: point["row"])
    assert len(targets) == 13, f"Expected 13 human-confirmed silhouettes, got {len(targets)}"
    golden = min(targets, key=lambda point: point["row"] + point["column"])
    fixture = {
        "image_sha256": hashlib.sha256(args.image.read_bytes()).hexdigest(),
        "annotation": "User confirmed all thirteen clips, with the upper-left clip as golden. Thresholded connected-component centroids define reference positions independently of matching.",
        "position_tolerance_pixels": 2,
        "reference_point": "Dark connected-component centroid on the input image.",
        "golden": {**golden, "half_width": 115, "half_height": 40, "angle": 0.71, "shape": "rotated_rectangle"},
        "search": [],
        "exclude": [],
        "expected": targets,
    }
    args.fixture.write_text(json.dumps(fixture, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
