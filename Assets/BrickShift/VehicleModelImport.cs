using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BrickShift
{
    internal sealed partial class VehicleModelImport
    {
        const long MaximumBytes = 12 * 1024 * 1024;
        const int MaximumReferences = 15000;
        const float Ldu = PartSpec.Stud / 20;
        const float WheelComponentTolerance = 1.5f; // LDU, including rounded legacy poses.
        static readonly char[] Separators = { ' ', '\t' };

        sealed class Section
        {
            public readonly List<(string Line, int Number)> Lines = new();
        }

        sealed class Document
        {
            public string Path;
            public Section Root = new();
            public readonly Dictionary<string, Section> Sections = new(StringComparer.OrdinalIgnoreCase);
        }

        [Serializable] sealed class Palette { public Swatch[] colors; }
        [Serializable] sealed class Swatch { public int code; public string rgba; }

        static readonly (string Rim, string Tyre, string Id, float Offset)[] wheelAssemblies =
        {
            ("6014a", "6015", "6014ac01", -6),
            ("30027a", "30028b", "30027ac01", 0),
            ("93595", "50951", "93595-50951", 0)
        };

        readonly Dictionary<string, Document> files = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, Color32> palette = new();
        readonly List<(string Name, Matrix4x4 Pose, Color32? Color)> missing = new();
        readonly HashSet<Section> active = new();
        readonly List<(string Name, Matrix4x4 Pose, Color32? Color)> references = new();
        readonly List<VehiclePart> parts = new();
        readonly string rootFolder;
        int visits;
        long bytes;

        VehicleModelImport(string rootFolder)
        {
            this.rootFolder = rootFolder;
            TextAsset asset = Resources.Load<TextAsset>("ImportedParts/ModelColors");
            if (asset != null)
                foreach (Swatch swatch in JsonUtility.FromJson<Palette>(asset.text).colors)
                    palette[swatch.code] = ImportedPartCatalog.Color(
                        uint.Parse(swatch.rgba, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }

        internal static (string Name, VehicleAssembly Assembly) Read(string path)
        {
            var result = Import(path, true);
            return (result.Name, result.Assembly);
        }

        internal static (string Name, VehicleAssembly Assembly, int Replaced, int Skipped) Import(string path, bool replaceOptional)
        {
            path = Path.GetFullPath(path.Trim().Trim('"'));
            if (!IsModel(path))
                throw new InvalidDataException("Выберите модель LDraw с расширением .ldr или .mpd.");
            var reader = new VehicleModelImport(Path.GetDirectoryName(path));
            Document document = reader.ReadDocument(path);
            reader.Expand(document, document.Root, Matrix4x4.identity, null, 0);
            reader.BuildParts();
            int replaced = reader.RestoreMissing(replaceOptional);
            if (reader.parts.Count == 0)
                throw new InvalidDataException("В файле нет деталей для мастерской.");
            SeatWheels(reader.parts);
            SeatLooseStuds(reader.parts);
            try
            {
                var assembly = VehicleAssembly.FromPlacedParts(Center(reader.parts));
                return (Path.GetFileNameWithoutExtension(path), assembly, replaced, reader.missing.Count - replaced);
            }
            catch (InvalidDataException) when (reader.missing.Count > 0)
            {
                string names = string.Join(", ", reader.missing.Select(item => item.Name).Distinct().Take(6));
                throw new InvalidDataException($"Не удалось сохранить все соединения. Проверьте недостающие детали — {names}.");
            }
        }

        static List<VehiclePart> Center(List<VehiclePart> parts)
        {
            VehiclePart wheel = parts.FirstOrDefault(part => part.IsWheel);
            Quaternion turn = Quaternion.identity;
            if (wheel != null)
            {
                Vector3 axle = wheel.Rotation * Vector3.right;
                if (Mathf.Abs(axle.y) > .01f)
                    throw new InvalidDataException("Опустите модель на колёса в LDraw перед импортом.");
                float yaw = Mathf.Atan2(axle.z, axle.x) * Mathf.Rad2Deg;
                turn = Quaternion.AngleAxis(Mathf.Repeat(yaw + 90, 180) - 90, Vector3.up);
            }

            var oriented = parts.Select(part => part.At(turn * part.Position, turn * part.Rotation)).ToList();
            Bounds bounds = oriented[0].Bounds;
            foreach (VehiclePart part in oriented) bounds.Encapsulate(part.Bounds);
            Vector3 offset = new(bounds.center.x, bounds.min.y, bounds.center.z);
            return oriented.Select(part => part.At(part.Position - offset, part.Rotation)).ToList();
        }

        Document ReadDocument(string path)
        {
            if (files.TryGetValue(path, out Document cached)) return cached;
            bytes += new FileInfo(path).Length;
            if (bytes > MaximumBytes)
                throw new InvalidDataException("Суммарный размер файлов LDraw превышает 12 МБ.");

            var document = new Document { Path = path };
            files.Add(path, document);
            Section selected = document.Root;
            bool firstNamedBlock = true;
            int number = 0;
            foreach (string raw in File.ReadLines(path))
            {
                number++;
                string line = raw.Trim();
                if (line.Length < 2) continue;
                string[] words = line.Split(Separators, 3, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 2) continue;
                if (words[0] == "0")
                {
                    if (words[1] == "FILE" && words.Length == 3)
                    {
                        string name = ModelName(words[2]);
                        selected = new Section();
                        if (!document.Sections.TryAdd(name, selected))
                            throw new InvalidDataException($"Повторяющаяся подмодель «{name}».");
                        if (firstNamedBlock) document.Root = selected;
                        firstNamedBlock = false;
                    }
                    else if (words[1] is "NOFILE" or "!DATA") selected = null;
                    else if (words[1] == "!COLOUR") DefineColor(line);
                    continue;
                }
                if (words[0] is "1" or "2" or "3" or "4" or "5")
                    selected?.Lines.Add((line, number));
            }
            return document;
        }

        void DefineColor(string line)
        {
            string[] fields = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            int code = Array.IndexOf(fields, "CODE");
            int value = Array.IndexOf(fields, "VALUE");
            int alpha = Array.IndexOf(fields, "ALPHA");
            if (code < 0 || code + 1 >= fields.Length || value < 0 || value + 1 >= fields.Length ||
                !int.TryParse(fields[code + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ||
                !uint.TryParse(fields[value + 1].TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                return;
            byte opacity = alpha >= 0 && alpha + 1 < fields.Length && byte.TryParse(fields[alpha + 1], out byte a) ? a : (byte)255;
            palette[id] = ImportedPartCatalog.Color((rgb << 8) | opacity);
        }

        void Expand(Document document, Section section, Matrix4x4 placement, Color32? mainColor, int depth)
        {
            if (depth > 48 || !active.Add(section))
                throw new InvalidDataException("Подмодели вложены слишком глубоко или ссылаются друг на друга.");
            foreach ((string line, int number) in section.Lines)
            {
                if (++visits > MaximumReferences)
                    throw new InvalidDataException("Модель содержит слишком много ссылок.");
                if (line[0] != '1')
                {
                    if (line[0] is '3' or '4')
                        throw new InvalidDataException($"{Path.GetFileName(document.Path)}:{number}. Встроенная геометрия без артикула пока не поддерживается.");
                    continue;
                }
                string[] fields = line.Split(Separators, 15, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != 15)
                    throw new InvalidDataException($"Неверная ссылка на деталь. Строка {number}.");
                string name = ModelName(fields[14]);
                Color32? color = ResolveColor(fields[1], mainColor);
                Matrix4x4 pose = placement * Transform(fields);

                if (document.Sections.TryGetValue(name, out Section child) && (IsModel(name) || !PartSpec.TryFindLDraw(name, out _)))
                {
                    if (IsModel(name) || child.Lines.Count > 0 && child.Lines.All(item => item.Line[0] == '1'))
                        Expand(document, child, pose, color, depth + 1);
                    else missing.Add((name, pose, color));
                }
                else if (IsModel(name))
                {
                    string path = ResolveModelPath(document.Path, name);
                    if (path == null) missing.Add((name, pose, color));
                    else
                    {
                        Document other = ReadDocument(path);
                        Expand(other, other.Root, pose, color, depth + 1);
                    }
                }
                else references.Add((name, pose, color));
            }
            active.Remove(section);
        }

        void BuildParts()
        {
            // LDraw files can place the rim and the rubber separately. The game
            // simulates their known combinations as a single running wheel.
            var tyres = references.Select((reference, index) => (Reference: reference, Index: index))
                .ToLookup(item => CanonicalWheelComponent(item.Reference.Name));
            var consumed = new HashSet<int>();
            for (int i = 0; i < references.Count; i++)
            {
                var rim = references[i];
                string id = CanonicalWheelComponent(rim.Name);
                foreach (var combination in wheelAssemblies)
                {
                    if (combination.Rim != id ||
                        !PartSpec.TryFindLDraw(combination.Id, out _))
                        continue;
                    Vector3 seat = rim.Pose.MultiplyPoint3x4(new Vector3(0, 0, combination.Offset));
                    Vector3 axis = rim.Pose.GetColumn(2);
                    float nearest = WheelComponentTolerance * WheelComponentTolerance;
                    int match = -1;
                    foreach (var item in tyres[combination.Tyre])
                    {
                        if (consumed.Contains(item.Index)) continue;
                        Matrix4x4 pose = item.Reference.Pose;
                        if (item.Reference.Name.Equals("30028.dat", StringComparison.OrdinalIgnoreCase))
                            // The old DAT forwards to 30028b with an offset and a turn.
                            pose *= Matrix4x4.TRS(new Vector3(5, 0, 0), Quaternion.AngleAxis(-90, Vector3.up), Vector3.one);
                        float distance = ((Vector3)pose.GetColumn(3) - seat).sqrMagnitude;
                        if (distance >= nearest || Mathf.Abs(Vector3.Dot(axis, pose.GetColumn(2))) < .999f)
                            continue;
                        nearest = distance;
                        match = item.Index;
                    }
                    if (match < 0) continue;
                    references[i] = (combination.Id, rim.Pose, rim.Color);
                    consumed.Add(match);
                    break;
                }
            }

            for (int i = 0; i < references.Count; i++)
            {
                if (consumed.Contains(i)) continue;
                var reference = references[i];
                if (!PartSpec.TryFindLDraw(reference.Name, out PartKind kind) ||
                    !PartSpec.Catalog[(int)kind].TryModelFrame(out Vector3 origin, out Quaternion basis))
                {
                    missing.Add(reference);
                    continue;
                }
                if (parts.Count >= VehicleLibrary.MaximumParts)
                    throw new InvalidDataException("Модель содержит больше 2500 деталей.");
                Quaternion rotation = Rotation(reference.Pose) * Quaternion.Inverse(basis);
                Vector3 point = Convert(reference.Pose.GetColumn(3)) * Ldu - rotation * origin;
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
                    throw new InvalidDataException("В модели есть некорректное положение детали.");
                parts.Add(new VehiclePart(parts.Count + 1, kind, point, rotation, WheelRole.Automatic,
                    importedColor: reference.Color));
            }
        }

        static string CanonicalWheelComponent(string name)
        {
            string id = name.ToLowerInvariant();
            if (id.EndsWith(".dat", StringComparison.Ordinal)) id = id[..^4];
            return id switch { "6014" => "6014a", "30028" => "30028b", _ => id };
        }

        static void SeatWheels(List<VehiclePart> parts)
        {
            var pins = parts.Where(part => part.Spec.Shape == PartShape.Axle)
                .SelectMany(part => Enumerable.Range(0, part.Spec.Mounts.Count)
                    .Select(part.WorldMount).Where(mount => mount.Kind == MountKind.AxlePin)).ToArray();
            var used = new HashSet<int>();
            foreach (VehiclePart wheel in parts.Where(part => part.IsWheel).ToArray())
            {
                float nearest = PartSpec.PinReach * PartSpec.PinReach;
                int match = -1;
                Vector3 offset = default;
                for (int i = 0; i < wheel.Spec.Mounts.Count; i++)
                {
                    Mount hub = wheel.WorldMount(i);
                    if (hub.Kind != MountKind.WheelHub) continue;
                    for (int j = 0; j < pins.Length; j++)
                    {
                        Mount pin = pins[j];
                        Vector3 delta = pin.Position - hub.Position;
                        if (used.Contains(j) || !hub.Faces(pin, Quaternion.identity) || delta.sqrMagnitude >= nearest ||
                            Vector3.ProjectOnPlane(delta, pin.Normal).sqrMagnitude > Ldu * Ldu)
                            continue;
                        nearest = delta.sqrMagnitude;
                        match = j;
                        offset = delta;
                    }
                }
                if (match < 0) continue;
                used.Add(match);
                parts[wheel.Id - 1] = wheel.At(wheel.Position + offset, wheel.Rotation);
            }
        }

        static void SeatLooseStuds(List<VehiclePart> parts)
        {
            // Some models seat a loose decorative part a fraction of a plate
            // away from its studs. Move only isolated parts onto free mounts.
            var links = VehicleAssembly.FindPlacedConnections(parts);
            var occupied = new HashSet<(int, int)>();
            foreach (PartConnection link in links)
            {
                occupied.Add((link.PartA, link.MountA));
                occupied.Add((link.PartB, link.MountB));
            }
            var connected = occupied.Select(mount => mount.Item1).ToHashSet();
            var seats = parts.Where(part => connected.Contains(part.Id))
                .SelectMany(part => Enumerable.Range(0, part.Spec.Mounts.Count)
                    .Where(i => !occupied.Contains((part.Id, i)))
                    .Select(i => (Part: part.Id, Index: i, Mount: part.WorldMount(i))))
                .Where(seat => seat.Mount.Kind is MountKind.Stud or MountKind.Socket).ToArray();
            float reach = PartSpec.Plate / 2 + .001f;
            foreach (VehiclePart part in parts.Where(part => !part.IsWheel && !connected.Contains(part.Id)).ToArray())
            {
                Vector3 best = default;
                int bestCount = 0;
                var mounts = Enumerable.Range(0, part.Spec.Mounts.Count).Select(part.WorldMount)
                    .Where(mount => mount.Kind is MountKind.Stud or MountKind.Socket).ToArray();
                var pairs = (from mount in mounts
                             from seat in seats
                             let target = seat.Mount
                             where mount.Accepts(target) && mount.Faces(target, Quaternion.identity)
                             let delta = target.Position - mount.Position
                             where delta.sqrMagnitude <= reach * reach
                             select (seat.Part, seat.Index, Delta: delta)).ToArray();
                foreach (var pair in pairs)
                {
                    if (occupied.Contains((pair.Part, pair.Index))) continue;
                    int count = pairs.Count(other => !occupied.Contains((other.Part, other.Index)) &&
                        (other.Delta - pair.Delta).sqrMagnitude < .000001f);
                    if (count < bestCount || count == bestCount && pair.Delta.sqrMagnitude >= best.sqrMagnitude)
                        continue;
                    best = pair.Delta;
                    bestCount = count;
                }
                if (bestCount == 0) continue;
                parts[part.Id - 1] = part.At(part.Position + best, part.Rotation);
                foreach (var pair in pairs)
                    if ((pair.Delta - best).sqrMagnitude < .000001f)
                        occupied.Add((pair.Part, pair.Index));
            }
        }

        string ResolveModelPath(string document, string relative)
        {
            if (Path.IsPathRooted(relative) || relative.Split('/').Contains("..") || relative.Contains(':')) return null;
            string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document), relative));
            if (!Path.GetRelativePath(rootFolder, path).StartsWith("..", StringComparison.Ordinal) && File.Exists(path)) return path;
            path = Path.Combine(rootFolder, relative);
            return File.Exists(path) ? path : null;
        }

        Color32? ResolveColor(string text, Color32? inherited)
        {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                if (code == 16) return inherited;
                if (palette.TryGetValue(code, out Color32 known)) return known;
            }
            if (text.Length == 9 && text.StartsWith("0x2", StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(text.Substring(3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                return ImportedPartCatalog.Color((rgb << 8) | 255);
            throw new InvalidDataException($"Неизвестный цвет LDraw «{text}».");
        }

        static Matrix4x4 Transform(string[] fields)
        {
            var a = new float[12];
            for (int i = 0; i < a.Length; i++)
                if (!float.TryParse(fields[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out a[i]) ||
                    !float.IsFinite(a[i]) || Mathf.Abs(a[i]) > 1000000)
                    throw new InvalidDataException("В модели есть некорректное положение детали.");
            return new Matrix4x4(new Vector4(a[3], a[6], a[9], 0), new Vector4(a[4], a[7], a[10], 0),
                new Vector4(a[5], a[8], a[11], 0), new Vector4(a[0], a[1], a[2], 1));
        }

        static Quaternion Rotation(Matrix4x4 pose)
        {
            Vector3 x = pose.GetColumn(0), y = pose.GetColumn(1), z = pose.GetColumn(2);
            if (!(Mathf.Abs(x.sqrMagnitude - 1) < .003f && Mathf.Abs(y.sqrMagnitude - 1) < .003f &&
                  Mathf.Abs(z.sqrMagnitude - 1) < .003f) || Vector3.Dot(Vector3.Cross(x, y), z) < .997f ||
                Mathf.Abs(Vector3.Dot(y, z)) > .002f || Mathf.Abs(Vector3.Dot(x, z)) > .002f ||
                Mathf.Abs(Vector3.Dot(x, y)) > .002f)
                throw new InvalidDataException("Масштабированные и зеркальные детали пока не поддерживаются.");
            return Quaternion.LookRotation(-Convert(z), -Convert(y));
        }

        static Vector3 Convert(Vector3 p) => new(p.x, -p.y, -p.z);
        static string ModelName(string name) => name.Trim().Replace('\\', '/');
        static bool IsModel(string path) => path.EndsWith(".ldr", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase);
    }
}
