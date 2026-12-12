"""Index standard LDraw footprints for the offline MPD repair pass."""
import json
import re
from pathlib import Path

from ldraw import Library


def export_sizes(geometry, output):
    rows = []
    for path in sorted(geometry.paths):
        part = re.fullmatch(r"parts/(\d+[a-z]?)\.dat", path)
        if not part:
            continue
        with geometry.zip.open(geometry.paths[path]) as stream:
            title = " ".join(stream.readline().decode("utf-8-sig", errors="replace").split())
        match = re.match(r"0 (Brick|Plate|Tile) (\d+) x (\d+)(?: x (\d+(?:\.\d+)?))?(?:$| with | without )", title)
        if not match or "Pattern" in title:
            continue
        family, depth, width, height = match.groups()
        layers = round(float(height) * 3) if height else (3 if family == "Brick" else 1)
        if 1 <= int(depth) <= 16 and 1 <= int(width) <= 32 and 1 <= layers <= 18:
            rows.append(dict(id=part[1], width=int(width), depth=int(depth), layers=layers, tile=family == "Tile"))
    output.write_text(json.dumps({"sizes": rows}, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    import os
    archive = Path(os.environ["LOCALAPPDATA"]) / "BrickShift/LDraw/complete.zip"
    export_sizes(Library(archive), Path(__file__).resolve().parents[2] /
                 "Assets/BrickShift/Resources/ImportedParts/ReplacementSizes.json")
