"""Read the subset of LDraw and LDCad used by the Brick Shift catalogue."""
from functools import lru_cache
import math
import re
from zipfile import ZipFile

IDENTITY = (1, 0, 0, 0, 1, 0, 0, 0, 1)
ZERO = (0, 0, 0)


def add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def mul(a, b):
    return tuple(sum(a[i + j] * b[j] for j in range(3)) for i in (0, 3, 6))


def compose(a, b):
    columns = [mul(a, b[i::3]) for i in range(3)]
    return tuple(v for row in zip(*columns) for v in row)


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def cross(a, b):
    x, y, z = a
    u, v, w = b
    return y*w-z*v, z*u-x*w, x*v-y*u


def determinant(m):
    return dot(m[:3], cross(m[3:6], m[6:]))


def archive_path(path):
    return path.lower().replace(chr(92), "/")


def grid(field):
    if not field:
        yield ZERO
        return
    tokens = field.split()
    counts, centered = [], []
    for _ in range(2):
        centered.append(tokens[0].upper() == "C")
        if centered[-1]:
            tokens.pop(0)
        counts.append(int(tokens.pop(0)))
    dx, dz = map(float, tokens)
    nx, nz = counts
    for x in range(nx):
        for z in range(nz):
            yield ((x - (nx - 1) / 2 * centered[0]) * dx, 0,
                   (z - (nz - 1) / 2 * centered[1]) * dz)


class Library:
    def __init__(self, path):
        self.zip = ZipFile(path)
        self.paths = {}
        for name in self.zip.namelist():
            clean = archive_path(name)
            if "/" in clean and not clean.startswith(("parts/", "p/")):
                clean = clean.split("/", 1)[1]
            self.paths[clean] = name

    @lru_cache(maxsize=16384)
    def lines(self, path):
        return self.zip.read(self.paths[path]).decode("utf-8-sig", errors="replace").splitlines()

    def resolve(self, name):
        name = archive_path(name)
        for folder in ("p/", "parts/"):
            if folder + name in self.paths:
                return folder + name
        raise ValueError(f"unresolved LDraw reference {name}")

    @lru_cache(maxsize=16384)
    def definition(self, path):
        faces, refs = [], []
        certified, cw, clipped, inverse = False, False, True, False
        for line in self.lines(path):
            token = line.split()
            if len(token) < 2:
                continue
            if token[:2] == ["0", "BFC"]:
                flags = token[2:]
                if "INVERTNEXT" in flags:
                    inverse = True
                if "CERTIFY" in flags:
                    certified = True
                if "NOCERTIFY" in flags:
                    certified = False
                if "CW" in flags or "CCW" in flags:
                    cw = "CW" in flags
                if "CLIP" in flags or "NOCLIP" in flags:
                    clipped = "CLIP" in flags
            elif token[0] == "1":
                fields = line.split(maxsplit=14)
                values = tuple(map(float, fields[2:14]))
                refs.append((self.resolve(fields[14]), int(fields[1], 0), values[:3], values[3:],
                             inverse, clipped))
                inverse = False
            elif token[0] in ("3", "4"):
                vertices = tuple(tuple(map(float, token[i:i+3])) for i in range(2, len(token), 3))
                faces.append((int(token[1], 0), vertices, cw, not (clipped and certified)))
        return faces, refs

    def triangles(self, root):
        used, triangles = set(), []
        # Mating studs and wheel pins are kept in the render mesh but omitted from the collision proxy.
        outer_stud = re.compile(r"p/(?:\d+/)?(?:stud(?:[23]?|el|el[0-9]+|logo[0-9]*)|wpin[0-9]*[a-z]?)\.dat$")

        def visit(path, pos, matrix, color, invert, two_sided, stud, ancestry):
            if path in ancestry or len(ancestry) > 48:
                raise ValueError(f"cyclic or deeply nested reference {path}")
            used.add(path)
            stud = stud or bool(outer_stud.fullmatch(path))
            faces, refs = self.definition(path)
            mirrored = determinant(matrix) < 0
            for code, points, cw, unclipped in faces:
                points = [add(pos, mul(matrix, point)) for point in points]
                for i in range(1, len(points)-1):
                    a, b, c = points[0], points[i], points[i+1]
                    if mirrored ^ cw ^ invert:
                        b, c = c, b
                    if a != b and b != c and c != a:
                        triangles.append((color if code == 16 else code, (a, b, c), two_sided or unclipped, stud))
            for child, code, offset, transform, flip, clip in refs:
                visit(child, add(pos, mul(matrix, offset)), compose(matrix, transform),
                      color if code == 16 else code, invert ^ flip, two_sided or not clip,
                      stud, (*ancestry, path))

        visit(root, ZERO, IDENTITY, 16, False, False, False, ())
        return triangles, used

    @lru_cache(maxsize=None)
    def credit(self, path):
        headers = self.lines(path)
        author = next((line[10:].strip() for line in headers if line.startswith("0 Author: ")), "")
        license_text = next((line[11:].strip() for line in headers if line.startswith("0 !LICENSE ")), "")
        history = [line[11:] for line in headers if line.startswith("0 !HISTORY ")]
        if not author or not re.search(r"CC BY (?:2\.0|4\.0)|CC0", license_text, re.I):
            raise ValueError(f"missing or unsupported license or author in {path}")
        return {"author": author, "license": license_text, "history": history}


class SnapLibrary:
    def __init__(self, geometry, patches):
        self.geometry = geometry
        self.patches = patches
        self.used = set()

    def bindings(self, root):
        self.used = set()
        return self._bindings(root)

    @lru_cache(maxsize=32768)
    def _entries(self, path):
        if path not in self.patches.paths:
            return []
        return [
            (match[1], dict((k.lower(), v) for k, v in re.findall(r"\[(\w+)=([^\]]*)\]", match[2])))
            for line in self.patches.lines(path)
            if (match := re.match(r"0 !LDCAD (SNAP_\w+)\b(.*)", line))
        ]

    def _bindings(self, path, inherited=True):
        entries = self._entries(path)
        if entries:
            self.used.add(path)
        result = []
        if inherited:
            for child, _, pos, matrix, _, _ in self.geometry.definition(path)[1]:
                result.extend(self.transform(self._bindings(child), pos, matrix))
        for kind, attrs in entries:
            if kind == "SNAP_CLEAR":
                clear_id = attrs.get("id")
                result = [item for item in result if clear_id and item[1].get("id") != clear_id]
                continue
            pos = tuple(map(float, attrs.get("pos", "0 0 0").split()))
            matrix = tuple(map(float, attrs.get("ori", "1 0 0 0 1 0 0 0 1").split()))
            if kind == "SNAP_INCL":
                if not inherited:
                    continue
                try:
                    ref = self.geometry.resolve(attrs["ref"])
                except ValueError:
                    # Shadow-only aliases are legal.
                    name = archive_path(attrs["ref"])
                    ref = next((d + name for d in ("p/", "parts/") if d + name in self.patches.paths), None)
                    if ref is None:
                        continue
                scale = tuple(map(float, attrs.get("scale", "1 1 1").split()))
                scaled = tuple(m * scale[i % 3] for i, m in enumerate(matrix))
                items = self._bindings(ref, False)
                for cell in grid(attrs.get("grid")):
                    transformed = self.transform(items, add(pos, mul(matrix, cell)), scaled)
                    if "id" in attrs:
                        transformed = [(k, dict(a, id=attrs["id"]), p, m) for k, a, p, m in transformed]
                    result.extend(transformed)
            else:
                result.extend((kind, attrs, add(pos, mul(matrix, cell)), matrix)
                              for cell in grid(attrs.get("grid")))
        return result

    @staticmethod
    def transform(items, pos, matrix):
        for k, attrs, point, basis in items:
            if determinant(matrix) < 0 and attrs.get("mirror", "").lower() == "none":
                continue
            combined = compose(matrix, basis)
            # Measure scale in the snap cylinder's basis, including nested rotated refs.
            lengths = [math.sqrt(dot(combined[i::3], combined[i::3])) for i in range(3)]
            radial = abs(lengths[0] - 1) < .001 and abs(lengths[2] - 1) < .001
            axial = abs(lengths[1] - 1) < .001
            mode = attrs.get("scale", "none").lower()
            same_radius_scale = abs(lengths[0] - lengths[2]) < .001
            if ((not axial and mode not in ("yonly", "yandr")) or
                    (not radial and (mode not in ("ronly", "yandr") or not same_radius_scale)) or
                    min(lengths) < .001):
                continue
            yield k, attrs, add(pos, mul(matrix, point)), combined
