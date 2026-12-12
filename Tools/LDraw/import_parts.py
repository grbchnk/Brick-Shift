"""Build Brick Shift's runtime assets from the official ZIP and its LDCad shadow ZIP."""
import argparse
from collections import Counter, defaultdict
import csv
import gzip
import hashlib
import json
import math
import os
from pathlib import Path
import re
import struct
import sys
import tempfile
from urllib.request import urlretrieve

from ldraw import Library, SnapLibrary, add, cross, dot, mul

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "Assets/BrickShift/Resources/ImportedParts"
EXCLUDED_CSV = Path(__file__).with_name("Excluded.csv")
ROTARY_PARTS = json.loads(Path(__file__).with_name("RotaryParts.json").read_text(encoding="utf-8"))
VEHICLE_PARTS = json.loads(Path(__file__).with_name("VehicleParts.json").read_text(encoding="utf-8"))
LDRAW_URL = "https://library.ldraw.org/library/updates/complete.zip"
SHADOW_URL = "https://github.com/RolandMelkert/LDCadShadowLibrary"
SHADOW_ZIP = "https://codeload.github.com/RolandMelkert/LDCadShadowLibrary/zip/refs/heads/main"
SCALE = .02  # 20 LDU per stud, .4 Unity units per stud.
PILOT = "3008 3034 4162 3455 3660b 3821 3822 60592 60601 3823 50745 2436b 4624 6157".split()
# Explicitly mapped wheel holding pins. The standard workshop pin is round, radius 4 LDU.
HOLDERS = {"4870", "6157", "12622", "18892", "24055", "24326"}
WHEELS = {"4624", "30027a", "11208", "34337", "42610", "4624c01"}
# This first broad pass uses families with conventional connection geometry.
RULES = (
    (r"^brick\s+\d+ x\s*\d+(?: x\s*\d+)?$", "Bricks"),
    (r"^plate\s+\d+ x\s*\d+(?: with (?:1|2) (?:centre |center )?studs?)?$", "Plates"),
    (r"^tile\s+\d+ x\s*\d+(?: with groove)?$", "Tiles"),
    (r"^brick.*\barch\b|^arch\b", "Arches"),
    (r"^slope (?:brick|plate)\b", "Slopes"),
    (r"^(?:(?:car|vehicle) )?mudguard\b", "Fenders"),
    (r"^bracket\b", "Side"),
    (r"^windscreen\b|^glass for window\b", "Glazing"),
    (r"^window\b", "Windows"),
    (r"^door\b", "Doors"),
)
PART_PATH = re.compile(r"parts/([a-z0-9]+)\.dat$")
EXCLUDED = re.compile(r"pattern|sticker|print|obsolete|needs work|train|aircraft|electric|technic|mechanism|garage|revolving|roller|sliding|(?<!without )wishbone|crane|piston|spring|suspension|baseplate", re.I)


def vec(point):
    return dict(zip("xyz", (round(x, 6) for x in point)))


def normalized_name(name):
    return " ".join(name.split())


def category(part_id, name):
    if part_id in ("13760", "17454"):
        return "Windows"
    if part_id in ROTARY_PARTS:
        return "Hinges"
    if part_id in VEHICLE_PARTS:
        return VEHICLE_PARTS[part_id]["category"]
    if part_id in WHEELS or re.search(r"^Wheel Rim .* (?:with Tyre|[Rr]ound Hole|[Nn]otched Hole)\b", name):
        return "Wheels"
    if part_id in HOLDERS or re.search(r"^Plate .* with [12] Wheel Pins?$", name):
        return "WheelMounts"
    for pattern, group in RULES:
        if re.search(pattern, name, re.I):
            return group
    return None


def bounds(points):
    dimensions = list(zip(*points))
    return tuple(map(min, dimensions)), tuple(map(max, dimensions))


def box(lo, hi):
    return {"center": vec((a + b) / 2 * SCALE for a, b in zip(lo, hi)),
            "size": vec((b - a) * SCALE for a, b in zip(lo, hi))}


def collision_boxes(triangles, envelope):
    """Scan mesh columns and merge occupied cells into a small compound collider."""
    lo, hi = bounds([p for triangle in triangles for p in triangle])
    for step in (2, 3, 4, 6, 8, 12, 16, 24):
        count = [max(1, math.ceil((b-a) / step)) for a, b in zip(lo, hi)]
        pitch = [(b-a) / n for a, b, n in zip(lo, hi, count)]
        if min(pitch) <= 0 or math.prod(count) > 40000:
            continue
        hits = defaultdict(set)
        for a, b, c in triangles:
            ux, _, uz = (q-p for p, q in zip(a, b))
            vx, _, vz = (q-p for p, q in zip(a, c))
            denominator = ux * vz - uz * vx
            if abs(denominator) < 1e-8:
                continue
            start_x = max(0, int((min(a[0], b[0], c[0])-lo[0]) / pitch[0]))
            end_x = min(count[0], 1+int((max(a[0], b[0], c[0])-lo[0]) / pitch[0]))
            start_z = max(0, int((min(a[2], b[2], c[2])-lo[2]) / pitch[2]))
            end_z = min(count[2], 1+int((max(a[2], b[2], c[2])-lo[2]) / pitch[2]))
            for x in range(start_x, end_x):
                ax = lo[0] + (x + .50001) * pitch[0] - a[0]
                for z in range(start_z, end_z):
                    az = lo[2] + (z + .50003) * pitch[2] - a[2]
                    u = (ax*vz - az*vx) / denominator
                    v = (ux*az - uz*ax) / denominator
                    if min(u, v, 1-u-v) >= -1e-8:
                        y = round(a[1] + u*(b[1]-a[1]) + v*(c[1]-a[1]), 5)
                        hits[x, z].add(y)
        cells = set()
        for (x, z), column in hits.items():
            levels = sorted(column)
            if len(levels) < 2:
                continue
            sections = [(levels[0], levels[-1])] if envelope or len(levels) % 2 else zip(levels[::2], levels[1::2])
            for bottom, top in sections:
                if top - bottom < 1e-4:
                    continue
                start = max(0, math.floor((bottom-lo[1])/pitch[1] + .5))
                stop = min(count[1], math.ceil((top-lo[1])/pitch[1] - .5))
                if start >= stop:
                    start = min(count[1]-1, int(((bottom+top)/2-lo[1])/pitch[1]))
                    stop = start + 1
                cells.update((x, y, z) for y in range(start, stop))
        result = []
        while cells:
            x, y, z = min(cells)
            end_x, end_y, end_z = x+1, y+1, z+1
            while (end_x, y, z) in cells:
                end_x += 1
            while all((i, y, end_z) in cells for i in range(x, end_x)):
                end_z += 1
            while all((i, end_y, j) in cells for i in range(x, end_x) for j in range(z, end_z)):
                end_y += 1
            cells.difference_update((i, k, j) for i in range(x, end_x)
                                    for k in range(y, end_y) for j in range(z, end_z))
            result.append(box(tuple(a+i*p for a, i, p in zip(lo, (x, y, z), pitch)),
                              tuple(a+i*p for a, i, p in zip(lo, (end_x, end_y, end_z), pitch))))
            if len(result) > 24:
                break
        if result and not cells and len(result) <= 24:
            return result
    raise ValueError("could not build a compound collider (24 boxes maximum)")


def mount_records(bindings, group, lo, hi, local, direction, rotary=None, extra_mounts=(), part_id=None):
    output = {}

    def record(kind, p, normal, key="", guide=None):
        axis_length = math.sqrt(dot(normal, normal))
        normal = tuple(a / axis_length for a in normal)
        if max(map(abs, normal)) < .999:
            return  # The editor currently snaps only in orthogonal orientations.
        p = local(p)
        item = {"kind": kind, "position": vec(q*SCALE for q in p), "normal": vec(normal)}
        if key:
            item["key"] = key
        if guide is not None:
            length = math.sqrt(dot(guide, guide))
            item["guide"] = vec(v / length for v in guide)
        output[(kind, key, *(round(x, 3) for x in (*p, *normal)))] = item

    for kind, attrs, pos, ori in bindings:
        axis = ori[1::3]
        normal = direction(tuple(-x for x in axis))
        gender = attrs.get("gender", "M").upper()
        caps = attrs.get("caps", "one").lower()
        centered = attrs.get("center", "").lower() == "true"
        if kind == "SNAP_CYL":
            raw = attrs.get("secs", "").split()
            sections = [(shape.upper(), float(radius), float(length)) for shape, radius, length
                        in zip(raw[::3], raw[1::3], raw[2::3])]
            if not sections:
                continue
            shape, radius, length = sections[0]
            radius *= math.sqrt(dot(ori[0::3], ori[0::3]))
            if caps in ("a", "one") and gender == "M" and shape == "R" and abs(radius-6) < .02 and length == 4:
                record("Stud", pos, normal)
            elif caps in ("b", "one") and gender == "F" and shape in ("S", "R") and abs(radius-6) < .02:
                if group != "Wheels":
                    record("Socket", pos, tuple(-x for x in normal))
            elif group == "Wheels" and gender == "F" and abs(normal[0]) > .99 and shape == "R" and radius == 4:
                # The stock shaft and wheel use a seat just inside the wheel's sidewall.
                point = list(local(pos))
                if abs(point[1]) > 1 or abs(point[2]) > 1:
                    continue
                sides = (-1, 1) if caps == "none" else ((-1,) if normal[0] > 0 else (1,))
                for side in sides:
                    face = (lo if side < 0 else hi)[0] - side*2.5
                    record("WheelHub", local((face, 0, 0), inverse=True), (side, 0, 0))
            elif group == "WheelMounts" and gender == "M" and shape == "R" and radius == 4 and abs(normal[0]) > .99:
                seat = 2.5 - (length / 2 if centered else 0)
                point = add(pos, tuple(-x * seat for x in axis))
                record("AxlePin", point, normal)
        elif kind == "SNAP_GEN" and attrs.get("group", "").lower().startswith(("win", "glwnd", "door")):
            key = "generic:" + attrs["group"].lower()
            facing = direction(ori[2::3])
            record("Insert" if gender == "M" else "Receptacle", pos,
                   facing if gender == "M" else tuple(-x for x in facing), key, direction(axis))
        elif kind == "SNAP_FGR" and attrs.get("group") and group in ("Doors", "Windows", "Glazing"):
            # Complementary fingers share the length of their central section.
            sequence = list(map(float, attrs.get("seq", "").split()))
            if len(sequence) not in (1, 3):
                continue
            gender = attrs.get("genderofs", "M").upper()
            if not centered:
                pos = add(pos, tuple(-x * sum(sequence) / 2 for x in axis))
            male = (gender == "M") == (len(sequence) == 1)
            key = f"fingers:{attrs['group'].lower()}:{sequence[len(sequence)//2]:g}"
            record("Insert" if male else "Receptacle", pos,
                   normal if male else tuple(-x for x in normal), key)
    if rotary and (mount := rotary.get("mount")):
        record(mount["kind"], rotary["pivot"], direction(mount["normal"]),
               mount["key"], direction(mount.get("guide", rotary["axis"])))
    for mount in extra_mounts:
        record(mount["kind"], mount["position"], direction(mount["normal"]), mount.get("key", ""),
               direction(guide) if (guide := mount.get("guide")) else None)
    # Keep old mount indices stable. The center of a handle accepts one clip,
    # while the two outer seats accept clips spaced a stud apart.
    for kind, attrs, pos, ori in bindings:
        if kind != "SNAP_CYL" or attrs.get("gender") != "M" or attrs.get("slide") != "true":
            continue
        axis = ori[1::3]
        if attrs.get("secs") == "R 4 28" and (group == "Glazing" or part_id == "48336"):
            offsets = (0,) if part_id == "48336" else (0, -10, 10)
            facing = (0, 1, 0)
        elif part_id == "4083" and attrs.get("secs") in ("R 4 16", "R 4 44"):
            offsets = (0,) if abs(axis[1]) > .99 else (0, -10, 10)
            facing = (0, 0, -1)
        else:
            continue
        for offset in offsets:
            record("Insert", add(pos, tuple(v * offset for v in axis)), direction(facing),
                   "clip:bar-4", direction(axis))
    return list(output.values())


def catalog_colors(geometry):
    colors = {}
    for line in geometry.lines("ldconfig.ldr"):
        match = re.search(r"0 !COLOUR .*?\sCODE\s+(\d+)\s+VALUE\s+#([A-Fa-f0-9]{6})(?:\s+EDGE\s+\S+)?(?:\s+ALPHA\s+(\d+))?", line)
        if match:
            rgb = int(match[2], 16)
            colors[int(match[1])] = (rgb << 8) | int(match[3] or 255)
    return colors


def mesh_bytes(triangles, colors):
    vertices, groups, lookup = [], defaultdict(list), {}
    for code, points, two_sided, _ in triangles:
        rgba = 0 if code == 16 else colors.get(code)
        if rgba is None and 0x2000000 <= code <= 0x2ffffff:
            rgba = (code & 0xffffff) << 8 | 255
        if rgba is None:
            raise ValueError(f"unrecognized face colour {code}")
        a, b, c = points
        ab = tuple(q-p for p, q in zip(a, b))
        ac = tuple(q-p for p, q in zip(a, c))
        normal = cross(ab, ac)
        length = math.sqrt(dot(normal, normal))
        if length < 1e-7:
            continue
        for sign, face in ((1, points), (-1, (a, c, b))) if two_sided else ((1, points),):
            for point in face:
                vertex = tuple(round(v*SCALE, 6) for v in point) + tuple(round(sign*v/length, 5) for v in normal)
                index = lookup.get(vertex)
                if index is None:
                    index = len(vertices)
                    lookup[vertex] = index
                    vertices.append(struct.pack("<6f", *vertex))
                groups[rgba].append(index)
    if not vertices:
        raise ValueError("no renderable triangles")
    content = [struct.pack("<ii", len(vertices), len(groups)), *vertices]
    for rgba, indices in sorted(groups.items()):
        content.extend((struct.pack("<Ii", rgba, len(indices)), struct.pack(f"<{len(indices)}i", *indices)))
    return gzip.compress(b"".join(content), mtime=0)


def atomic_write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as handle:
        temp = Path(handle.name)
        handle.write(data)
    try:
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)


def write_json(path, data):
    atomic_write(path, (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode())


def archive_hash(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_metadata(path, key):
    if not path:
        return {}
    open_file = gzip.open if path.suffix == ".gz" else open
    with open_file(path, "rt", encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        if key not in (reader.fieldnames or ()):
            raise ValueError(f"{path} requires a {key} column")
        return {row[key].strip().lower(): row for row in reader if row[key].strip()}


def source_geometry_frame(triangles, wheel, bindings):
    wheel_axis = 0  # Wheel DATs usually point along Z. Some have an X or Y axle.
    if wheel:
        min_point, max_point = bounds([p for _, pts, _, _ in triangles for p in pts])
        span = [b-a for a, b in zip(min_point, max_point)]
        wheel_axis = min(range(3), key=span.__getitem__)
        for kind, attrs, point, basis in bindings:
            if kind != "SNAP_CYL" or attrs.get("gender", "M").upper() != "F":
                continue
            sections = attrs.get("secs", "").upper().split()
            if len(sections) < 3 or sections[0] != "R" or float(sections[1]) != 4:
                continue
            axis = max(range(3), key=lambda i: abs(basis[1 + i * 3]))
            if abs(basis[1 + axis * 3]) > .99 and all(
                    abs(point[i] - (min_point[i] + max_point[i])/2) < 1 for i in range(3) if i != axis):
                wheel_axis = axis
                break

    def direction(p):
        if not wheel or wheel_axis == 0:
            return p[0], -p[1], -p[2]
        return (p[2], -p[1], p[0]) if wheel_axis == 2 else (p[1], p[0], -p[2])

    collider_faces = [tuple(map(direction, pts)) for _, pts, _, stud in triangles if not stud]
    a, b = bounds([p for pts in collider_faces for p in pts])
    center = tuple((x+y)/2 for x, y in zip(a, b))

    return direction, center, wheel_axis


def build_part(part_id, path, title, group, geo, shadow, colors, fields, rb, builtin=False):
    triangles, used = geo.triangles(path)
    vehicle_part = VEHICLE_PARTS.get(part_id, {})
    if tyre := vehicle_part.get("tyre"):
        tyre_triangles, tyre_files = geo.triangles(geo.resolve(tyre + ".dat"))
        triangles.extend((256 if code == 16 else code, points, two_sided, stud)
                         for code, points, two_sided, stud in tyre_triangles)
        used.update(tyre_files)
    licenses = {file: geo.credit(file) for file in sorted(used)}
    lines = geo.lines(path)
    keywords = " ".join(line for line in lines if line.startswith("0 !KEYWORDS"))
    get_id = lambda name: (match[1].lower() if (match := re.search(rf"\b{name}\s+([a-z0-9-]+)", keywords, re.I)) else "")
    rb_id = fields.get("rebrickable_id") or get_id("Rebrickable")
    rb_row = rb.get(rb_id or part_id, {})
    if not rb_id and rb_row:
        rb_id = rb_row["part_num"]
    bl_id = fields.get("bricklink_id") or get_id("BrickLink")
    listed_color = next((int(match[1]) for line in lines if (match := re.match(r"0 !CMDLINE -c(\d+)", line))), None)
    if listed_color is None and group == "Glazing":
        listed_color = 47
    rgba = colors.get(listed_color, 0)
    wheel = group == "Wheels"
    bindings = shadow.bindings(path)
    direction, center, wheel_axis = source_geometry_frame(triangles, wheel, bindings)

    def local(p, inverse=False):
        if inverse:
            return direction(add(p, center))  # These basis changes are self-inverse.
        return tuple(x-y for x, y in zip(direction(p), center))

    faces = [(code, tuple(map(local, pts)), two_sided, stud) for code, pts, two_sided, stud in triangles]
    physical = [pts for _, pts, _, stud in faces if not stud]
    lo, hi = bounds([p for pts in physical for p in pts])
    render_lo, render_hi = bounds([p for _, pts, _, _ in faces for p in pts])
    size = [x-y for x, y in zip(render_hi, render_lo)]
    rotary = ROTARY_PARTS.get(part_id)
    mounts = mount_records(bindings, group, lo, hi, local, direction, rotary, vehicle_part.get("mounts", ()), part_id)
    if not mounts:
        raise ValueError("no compatible points in LDCad shadow data")
    if wheel and not any(m["kind"] == "WheelHub" for m in mounts):
        raise ValueError("no supported round wheel hub")
    if group == "WheelMounts" and not any(m["kind"] == "AxlePin" for m in mounts):
        raise ValueError("no supported round wheel pin")
    boxes = ([box(lo, hi)] if builtin or wheel or group in ("Bricks", "Plates", "Tiles") else
             collision_boxes(physical, group in ("Slopes", "Arches", "Fenders", "Side", "Accessories", "Body", "Clips")))
    enclosure = math.prod(b-a for a, b in zip(lo, hi))
    volume = abs(sum(dot(a, cross(b, c))/6 for _, (a, b, c), _, _ in faces))
    if not .015*enclosure <= volume <= 1.1*enclosure:
        volume = enclosure * (.52 if group in ("Bricks", "Plates", "Tiles", "Slopes") else .28)
    # 1 LDU = 0.4 mm, 1 g/cm³ = .001 g/mm³. ABS / clear plastic / rubber density.
    density = 1.14 if wheel and "tyre" in title.lower() else 1.20 if rgba and rgba & 255 < 255 else 1.05
    source = fields.get("source", "").strip()
    if any(fields.get(k) for k in ("name", "mass_g", "bricklink_id", "rebrickable_id")) and not source:
        raise ValueError("enriched metadata requires a source")
    mass = float(fields["mass_g"]) if fields.get("mass_g") else 0
    if not math.isfinite(mass) or mass < 0:
        raise ValueError("invalid catalog mass")
    name = fields.get("name") or (rotary and rotary["name"]) or vehicle_part.get("name") or rb_row.get("name") or title
    data = mesh_bytes(faces, colors)
    tag = hashlib.sha256(data).hexdigest()[:12]
    entry = {
        "id": part_id, "officialName": title, "name": name, "category": group,
        "modelFrame": True, "modelAxis": wheel_axis, "modelOrigin": vec(-x*SCALE for x in center),
        "brickLinkId": bl_id, "rebrickableId": rb_id,
        "dimensionsMm": vec(d*.4 for d in size),
        "massGrams": round(mass or max(.03, volume * .4**3 * density / 1000), 3),
        "massSource": source if mass else "estimate", "metadataSource": source or ("Rebrickable" if rb_row else "LDraw"),
        "bounds": box(lo, hi), "visualBounds": box(render_lo, render_hi),
        "volumes": boxes, "mesh": f"Meshes/{part_id}-{tag}", "rgba": f"{rgba:08x}",
        "wheel": wheel, "rubber": wheel and "tyre" in title.lower(),
    }
    if tyre:
        entry["tyreTread"] = "Slick"
    if rotary:
        entry["rotaryJoint"] = {key: rotary[key] for key in ("kind", "mateIds", "baseId", "topId") if key in rotary}
        entry["rotaryJoint"].update(pivot=vec(v*SCALE for v in local(rotary["pivot"])),
                                    axis=vec(direction(rotary["axis"])))
    return entry, data, mounts, licenses, set(shadow.used)



def export_stock_visuals(geo, colors, output, dry_run):
    """Adapt LDraw donor meshes to the stock workshop parts."""
    mapping = read_metadata(Path(__file__).with_name("StockVisuals.csv"), "kind")
    stock, credits, all_files = {}, {}, {}

    def prepare(donor, form):
        source = geo.resolve(donor + ".dat")
        faces, dependencies = geo.triangles(source)
        conversion = ((lambda v: (v[2], -v[1], v[0])) if form == "wheel" else
                      (lambda v: (v[0], -v[1], -v[2])))
        rendered = [face for face in faces if not face[3] or form != "shell"]
        if not rendered:
            raise ValueError(f"{donor}: no renderable stock geometry")
        lo, hi = bounds([conversion(p) for _, pts, _, _ in rendered for p in pts])
        center = tuple((a+b)/2 for a, b in zip(lo, hi))

        def local(point):
            return tuple(value-origin for value, origin in zip(conversion(point), center))

        physical = [local(p) for _, pts, _, connector in rendered for p in pts
                    if not connector or form in ("wheel", "connector")]
        physical_lo, physical_hi = bounds(physical or [local(p) for _, pts, _, _ in rendered for p in pts])
        render_lo, render_hi = bounds([local(p) for _, pts, _, _ in rendered for p in pts])
        data = mesh_bytes([(code, tuple(map(local, pts)), two_sided, False)
                           for code, pts, two_sided, _ in rendered], colors)
        tag = hashlib.sha256(data).hexdigest()[:12]
        key = f"Meshes/stock{donor}-{tag}"
        if not dry_run:
            atomic_write(output / (key + ".bytes"), data)
        all_files.update({file: geo.credit(file) for file in sorted(dependencies)})
        return {
            "id": donor, "officialName": normalized_name(geo.lines(source)[0][2:].lstrip("~_")),
            "mesh": key, "rgba": "00000000",
            "bounds": box(physical_lo, physical_hi), "visualBounds": box(render_lo, render_hi),
            "dimensionsMm": vec((b-a)*.4 for a, b in zip(render_lo, render_hi)),
            "massSource": "estimate", "modelFrame": True, "modelAxis": 2 if form == "wheel" else 0,
            "modelOrigin": vec(-x*SCALE for x in center),
        }, sorted(dependencies)

    prepared = {}
    for entry in mapping.values():
        donor, form = entry["donor"], entry["form"]
        if (donor, form) not in prepared:
            prepared[donor, form] = prepare(donor, form)
        item, files = prepared[donor, form]
        stock[entry["kind"]] = {"kind": entry["kind"], "item": item, "quarterTurns": int(entry["turn"]),
                                "rebuildConnectors": form == "shell"}
        credits[entry["kind"]] = files
    stud, credits["Stud primitive"] = prepare("stud", "connector")
    pin, credits["Wheel pin primitive"] = prepare("wpin", "connector")
    if not dry_run:
        write_json(output / "StockVisuals.json", {"parts": list(stock.values()), "stud": stud, "pin": pin})
        write_json(output / "StockAttribution.json", {
            "source": LDRAW_URL, "project": "https://library.ldraw.org/",
            "archiveSha256": archive_hash(Path(geo.zip.filename)),
            "changes": "Flattened, scaled and adapted visual geometry for Brick Shift stock parts.",
            "parts": credits, "files": dict(sorted(all_files.items())),
            "notices": {name: "\n".join(geo.lines(name.lower())) for name in
                        ("CAreadme.txt", "CAlicense.txt", "CAlicense4.txt") if name.lower() in geo.paths},
        })
    return len(stock)


def run(args):
    geo, patches = Library(args.ldraw), Library(args.shadow)
    shadow = SnapLibrary(geo, patches)
    colors = catalog_colors(geo)
    if args.mode == "stock":
        count = export_stock_visuals(geo, colors, args.output, args.dry_run)
        print(f"Prepared {count} stock visuals and two reusable connector meshes")
        return
    builtins, canonical = set(), set()
    for line in (OUTPUT / "Builtins.txt").read_text(encoding="utf-8-sig").splitlines():
        fields = line.split()
        if len(fields) >= 2:
            canonical.add(fields[1])
            builtins.update(fields[1:])
    local_metadata = read_metadata(args.metadata, "ldraw_id")
    rebrickable = read_metadata(args.rebrickable, "part_num")
    explicit = set(args.parts or PILOT) if args.mode == "pilot" or args.parts else set()
    catalog, builtin_meshes, joints, credit, aliases = {}, {}, {}, {}, {}
    names = {normalized_name(geo.lines(f"parts/{part_id}.dat")[0][2:]).casefold()
             for part_id in builtins if f"parts/{part_id}.dat" in geo.paths}
    exclusions = read_metadata(EXCLUDED_CSV, "ldraw_id") if EXCLUDED_CSV.is_file() else {}
    success, failures, skipped = Counter(), {}, Counter()
    files, file_credit, shadow_paths = {}, {}, {}
    candidates = [(match[1], path) for path in sorted(geo.paths) if (match := PART_PATH.fullmatch(path))]
    candidates.extend((part_id, geo.resolve(config["rim"] + ".dat"))
                      for part_id, config in VEHICLE_PARTS.items() if "rim" in config)
    for part_id, path in candidates:
        with geo.zip.open(geo.paths[path]) as stream:
            title = normalized_name(stream.readline().decode("utf-8-sig", errors="replace")[2:])
        title = VEHICLE_PARTS.get(part_id, {}).get("officialName", title)
        if title.startswith(("~Moved to ", "=")):
            refs = geo.definition(path)[1]
            if len(refs) == 1 and (target := PART_PATH.fullmatch(refs[0][0])):
                aliases[part_id] = target[1]
            continue
        if explicit and part_id not in explicit:
            continue
        group = args.include.get(part_id) or category(part_id, title)
        builtin = part_id in builtins
        if builtin and (part_id not in canonical or group not in ("Bricks", "Plates", "Tiles", "Arches", "Slopes", "Side")):
            skipped["builtin"] += 1
            continue
        if part_id in exclusions:
            failures[part_id] = f"{title}: {exclusions[part_id]['reason']}"
            continue
        curated = part_id in ROTARY_PARTS or part_id in VEHICLE_PARTS
        if (not group or (not curated and (not re.fullmatch(r"[0-9]{3,6}[a-z]?(?:c[0-9]{2})?", part_id) or
                                           EXCLUDED.search(title))) or title.startswith(("~", "_"))):
            continue
        if group in ("Windows", "Doors", "Glazing") and re.search(r" x\s*(?:1[0-9]|[2-9][0-9])\b", title):
            continue
        # Mold variants without a meaningful distinct description should appear once.
        if not builtin and title.casefold() in names:
            skipped["same name"] += 1
            continue
        try:
            entry, data, mounts, sources, snaps = build_part(
                part_id, path, title, group, geo, shadow, colors, local_metadata.get(part_id, {}), rebrickable, builtin=builtin)
        except (ValueError, KeyError) as error:
            failures[part_id] = f"{title}: {error}"
            continue
        files[entry["mesh"]] = data
        (builtin_meshes if builtin else catalog)[part_id] = entry
        joints[part_id] = {"id": part_id, "mounts": mounts}
        credit[part_id] = {"geometry": list(sources), "shadow": sorted(snaps)}
        file_credit.update(sources)
        shadow_paths.update({file: patches.lines(file) for file in snaps})
        names.add(title.casefold())
        if not builtin:
            success[group] += 1
            if len(catalog) % 100 == 0:
                print(f"Converted {len(catalog)} parts...", file=sys.stderr, flush=True)

    # Drop standalone inserts for which neither the player nor this catalogue has a mate.
    def key(m):
        return m.get("key")
    while True:
        counterpart = {(m["kind"], key(m)) for p in joints.values() for m in p["mounts"] if key(m)}
        orphaned = [i for i, p in joints.items() if not any(
            not key(m) or ("Insert" if m["kind"] == "Receptacle" else "Receptacle", key(m)) in counterpart
            for m in p["mounts"]) and i in catalog]
        if not orphaned:
            break
        for part_id in orphaned:
            entry = catalog.pop(part_id)
            success[entry["category"]] -= 1
            files.pop(entry["mesh"])
            joints.pop(part_id)
            credit.pop(part_id)
            failures[part_id] = f"{entry['officialName']}: missing matching insert or frame"

    resolved_aliases = {}
    for alias, target in aliases.items():
        seen = {alias}
        while target in aliases and target not in seen:
            seen.add(target)
            target = aliases[target]
        if alias not in builtins and (target in catalog or target in builtins):
            resolved_aliases[alias] = target
    report = {"imported": len(catalog), "builtinMeshCandidates": len(builtin_meshes), "categories": dict(success), "skipped": dict(skipped),
              "requestedButUnavailable": sorted(explicit - catalog.keys() - builtins), "rejected": failures}
    if not catalog and not builtin_meshes:
        raise SystemExit(json.dumps(report, ensure_ascii=False, indent=2))
    if not args.dry_run:
        out = args.output.resolve()
        if args.mode == "bulk" and not args.parts:
            from replacement_sizes import export_sizes
            export_stock_visuals(geo, colors, out, False)
            export_sizes(geo, out / "ReplacementSizes.json")
        for mesh, data in files.items():
            atomic_write(out / (mesh + ".bytes"), data)
        source_paths = {path for record in credit.values() for path in record["geometry"]}
        snap_paths = {path for record in credit.values() for path in record["shadow"]}
        write_json(out / "LDrawAttribution.json", {
            "source": LDRAW_URL, "project": "https://library.ldraw.org/",
            "archiveSha256": archive_hash(args.ldraw),
            "changes": "Flattened, reoriented, scaled and triangulated for Brick Shift. Generated simplified collision proxies.",
            "parts": {i: record["geometry"] for i, record in credit.items()},
            "files": {p: file_credit[p] for p in sorted(source_paths)},
            "notices": {name: "\n".join(geo.lines(name.lower())) for name in
                        ("CAreadme.txt", "CAlicense.txt", "CAlicense4.txt") if name.lower() in geo.paths},
        })
        write_json(out / "LDCadAttribution.json", {
            "source": SHADOW_URL, "license": "https://creativecommons.org/licenses/by-sa/4.0/",
            "archiveSha256": archive_hash(args.shadow),
            "changes": "Adapted snapping data for Brick Shift. Adapted snapping dataset is licensed CC BY-SA 4.0.",
            "parts": {i: record["shadow"] for i, record in credit.items()},
            "files": {p: [line for line in shadow_paths[p] if line.startswith(("0 Author:", "0 !HISTORY"))] for p in sorted(snap_paths)},
            "notice": "\n".join(patches.lines("license.md")),
        })
        write_json(out / "ModelColors.json", {"colors": [
            {"code": code, "rgba": f"{rgba:08x}"} for code, rgba in sorted(colors.items())
        ]})
        write_json(out / "Connections.json", {"parts": list(joints.values())})
        write_json(out / "Catalog.json", {"parts": list(catalog.values()),
                                         "builtins": list(builtin_meshes.values()),
                                         "aliases": [{"id": a, "target": b} for a, b in sorted(resolved_aliases.items())]})
    if args.report:
        write_json(args.report, report)
    print(json.dumps({k: v for k, v in report.items() if k != "rejected"}, ensure_ascii=False, indent=2))


def main():
    cache = Path(os.environ.get("LOCALAPPDATA", Path.home() / ".cache")) / "BrickShift/LDraw"
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ldraw", type=Path, default=cache / "complete.zip")
    parser.add_argument("--shadow", type=Path, default=cache / "shadow.zip")
    parser.add_argument("--download", action="store_true", help="Download missing upstream ZIPs")
    parser.add_argument("--mode", choices=("pilot", "bulk", "stock"), default="pilot")
    parser.add_argument("--parts", nargs="+", help="Import only these LDraw IDs")
    parser.add_argument("--output", type=Path, help="Defaults to the cache for a pilot and Assets for bulk")
    parser.add_argument("--include", nargs="*", default=[], metavar="ID:CATEGORY",
                        help="Also consider specific unprinted parts outside the default name rules")
    parser.add_argument("--metadata", type=Path, help="Permitted enrichment CSV keyed by ldraw_id")
    parser.add_argument("--rebrickable", type=Path, help="Permitted parts.csv or parts.csv.gz export")
    parser.add_argument("--report", type=Path, help="Write detailed rejection report")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()
    if args.output is None:
        args.output = cache / "pilot" if args.mode == "pilot" or args.parts else OUTPUT
    allowed = {name for _, name in RULES} | {"WheelMounts", "Wheels", "Hinges", "Accessories", "Body", "Clips"}
    try:
        args.include = dict(item.lower().split(":", 1) for item in args.include)
        args.include = {part: next(name for name in allowed if name.lower() == group) for part, group in args.include.items()}
    except (ValueError, StopIteration):
        parser.error("--include expects ID:CATEGORY, using a supported category")
    for destination, url in ((args.ldraw, LDRAW_URL), (args.shadow, SHADOW_ZIP)):
        if not destination.is_file():
            if not args.download:
                parser.error(f"missing {destination}. Pass --download or supply the local ZIP path.")
            destination.parent.mkdir(parents=True, exist_ok=True)
            partial = destination.with_suffix(".partial")
            try:
                urlretrieve(url, partial)
                partial.replace(destination)
            finally:
                partial.unlink(missing_ok=True)
    run(args)


if __name__ == "__main__":
    main()
