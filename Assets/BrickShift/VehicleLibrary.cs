using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BrickShift
{
    internal sealed class VehicleLibrary
    {
        const int Version = 1;
        const string Extension = ".brickshift";
        const long MaximumFileBytes = 16 * 1024 * 1024;
        internal const int MaximumParts = 2500;
        readonly string directory;

        [Serializable] internal sealed class Entry
        {
            public int version;
            public string name;
            public long savedUtcTicks;
            [NonSerialized] internal string FilePath;
            public SavedPart[] parts;
            public SavedLink[] connections;

            internal VehicleAssembly Open()
            {
                if (version != Version)
                    throw new InvalidDataException($"Версия сохранения {version} не поддерживается.");
                if (parts == null || parts.Length == 0 || parts.Length > MaximumParts || connections == null)
                    throw new InvalidDataException("В сохранении отсутствует полная сборка.");

                var result = new List<VehiclePart>(parts.Length);
                var index = new Dictionary<int, VehiclePart>();
                foreach (SavedPart saved in parts)
                {
                    if (saved == null || saved.id < 1 || saved.id == int.MaxValue || index.ContainsKey(saved.id) ||
                        !Finite(saved.position) || !Finite(saved.rotation) || !Enum.IsDefined(typeof(PartPaint), saved.paint) ||
                        (saved.role & ~(WheelRole.Steering | WheelRole.Driven | WheelRole.InvertedSteering | WheelRole.Automatic)) != 0)
                        throw new InvalidDataException("Некорректная деталь в сохранении.");
                    var part = new VehiclePart(saved.id, saved.ResolveKind(), saved.position, saved.rotation.normalized,
                        saved.role, saved.paint, saved.customColor ? saved.color : (Color32?)null, saved.mirrored,
                        saved.controlRoot).WithGroup(saved.group);
                    if (saved.jointAngles is { Length: > 0 })
                    {
                        int length = part.Spec.Articulation?.segments.Length ?? (part.Spec.Turntable || part.Spec.PivotDoor ? 1 : 0);
                        if (length != saved.jointAngles.Length) throw new InvalidDataException("Неверное число шарниров.");
                        for (int i = 0; i < length; i++)
                        {
                            float angle = saved.jointAngles[i];
                            Vector2 limits = part.Spec.WorkshopLimits(i);
                            if (!(angle >= limits.x && angle <= limits.y)) throw new InvalidDataException("Недопустимый угол шарнира.");
                        }
                        part = part.WithAngles((float[])saved.jointAngles.Clone());
                    }
                    index.Add(part.Id, part);
                    result.Add(part);
                }

                var links = new List<PartConnection>(connections.Length);
                foreach (SavedLink link in connections)
                {
                    if (link == null || link.a == link.b || link.first == null || link.second == null ||
                        !index.TryGetValue(link.a, out VehiclePart a) || !index.TryGetValue(link.b, out VehiclePart b))
                        throw new InvalidDataException("Сохранение содержит ссылку на отсутствующую деталь.");
                    links.Add(new PartConnection(a.Id, link.first.Resolve(a.Spec), b.Id, link.second.Resolve(b.Spec)));
                }
                return VehicleAssembly.Restore(result, links);
            }
        }

        [Serializable] internal sealed class SavedPart
        {
            public int id;
            public string stock, ldraw, group;
            public DriveClass axleVariant;
            public Vector3 position;
            public Quaternion rotation;
            public PartPaint paint;
            public WheelRole role;
            public bool customColor, mirrored, controlRoot;
            public float[] jointAngles;
            public Color32 color;

            internal SavedPart(VehiclePart part)
            {
                id = part.Id;
                group = part.GroupId;
                controlRoot = part.IsControlRoot;
                jointAngles = part.JointAngles;
                PartKind baseKind = part.Spec.AxleBaseKind ?? part.Kind;
                if (part.Spec.AxleBaseKind.HasValue)
                    axleVariant = part.Spec.AxleTuning.Class;
                if (Enum.IsDefined(typeof(PartKind), baseKind))
                    stock = baseKind.ToString();
                else
                    ldraw = part.Spec.LDrawId;
                position = part.Position;
                rotation = part.Rotation;
                paint = part.Paint;
                role = part.Role;
                customColor = part.SourceColor.HasValue;
                color = part.SourceColor.GetValueOrDefault();
                mirrored = part.Mirrored;
            }

            internal PartKind ResolveKind()
            {
                PartKind baseKind = ResolveBaseKind();
                if (axleVariant == DriveClass.Passive) return baseKind;
                if (PartSpec.TryFindAxleVariant(baseKind, axleVariant, out PartKind kind)) return kind;
                throw new InvalidDataException($"Для детали «{ldraw ?? stock}» нет варианта привода {axleVariant}.");
            }

            PartKind ResolveBaseKind()
            {
                if (!string.IsNullOrEmpty(stock) && Enum.TryParse(stock, false, out PartKind kind) &&
                    Enum.IsDefined(typeof(PartKind), kind) && kind.ToString() == stock)
                    return kind;
                if (!string.IsNullOrWhiteSpace(ldraw) && PartSpec.TryFindLDraw(ldraw, out kind))
                    return kind;
                throw new InvalidDataException($"Нет детали «{ldraw ?? stock}» в каталоге.");
            }
        }

        [Serializable] internal sealed class SavedMount
        {
            public int index;
            public MountKind kind;
            public Vector3 point, normal, guide;
            public string key;

            internal SavedMount(PartSpec spec, int index)
            {
                this.index = index;
                Mount mount = spec.Mounts[index];
                kind = mount.Kind;
                point = mount.Position;
                normal = mount.Normal;
                guide = mount.Guide;
                key = mount.Key;
            }

            internal int Resolve(PartSpec spec)
            {
                bool Same(Mount mount) => mount.Kind == kind && (mount.Key ?? "") == (key ?? "") &&
                    (mount.Position - point).sqrMagnitude <= .000004f &&
                    (mount.Normal - normal).sqrMagnitude <= .0001f &&
                    (mount.Guide - guide).sqrMagnitude <= .0001f;
                if ((uint)index < (uint)spec.Mounts.Count && Same(spec.Mounts[index]))
                    return index;
                int found = -1;
                for (int i = 0; i < spec.Mounts.Count; i++)
                {
                    if (!Same(spec.Mounts[i])) continue;
                    if (found >= 0)
                        throw new InvalidDataException($"Крепление детали «{spec.Name}» неоднозначно.");
                    found = i;
                }
                if (found < 0)
                    throw new InvalidDataException($"Крепление детали «{spec.Name}» изменилось в каталоге.");
                return found;
            }
        }

        [Serializable] internal sealed class SavedLink
        {
            public int a, b;
            public SavedMount first, second;

            internal SavedLink(PartConnection link, IReadOnlyDictionary<int, VehiclePart> parts)
            {
                a = link.PartA;
                b = link.PartB;
                first = new SavedMount(parts[a].Spec, link.MountA);
                second = new SavedMount(parts[b].Spec, link.MountB);
            }
        }

        internal VehicleLibrary(string root = null) =>
            directory = root ?? Path.Combine(Application.persistentDataPath, "Vehicles");

        internal static Entry Starter()
        {
            TextAsset asset = Resources.Load<TextAsset>("StarterVehicle");
            if (asset == null)
                throw new InvalidDataException("Стартовая машина отсутствует в ресурсах игры.");
            return JsonUtility.FromJson<Entry>(asset.text);
        }

        internal static IEnumerable<Entry> Featured()
        {
            foreach (TextAsset asset in Resources.LoadAll<TextAsset>("Vehicles").OrderBy(asset => asset.name, StringComparer.Ordinal))
                yield return JsonUtility.FromJson<Entry>(asset.text);
        }

        internal IReadOnlyList<Entry> Read(out int damaged)
        {
            damaged = 0;
            if (!Directory.Exists(directory)) return Array.Empty<Entry>();
            var result = new List<Entry>();
            foreach (string file in Directory.EnumerateFiles(directory, "*" + Extension))
            {
                try
                {
                    if (new FileInfo(file).Length > MaximumFileBytes)
                        throw new InvalidDataException("Файл сохранения слишком большой.");
                    Entry entry = JsonUtility.FromJson<Entry>(File.ReadAllText(file));
                    if (entry == null || string.IsNullOrWhiteSpace(entry.name) || entry.name.Length > 80 ||
                        entry.parts == null || entry.parts.Length == 0 || entry.parts.Length > MaximumParts)
                        throw new InvalidDataException("Повреждён заголовок сохранения.");
                    entry.FilePath = file;
                    result.Add(entry);
                }
                catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException)
                {
                    damaged++;
                }
            }
            return result.OrderByDescending(entry => entry.savedUtcTicks).ThenBy(entry => entry.name).ToArray();
        }

        internal Entry Save(string name, VehicleAssembly assembly)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 80)
                throw new InvalidDataException("Введите название длиной от 1 до 80 символов.");
            if (assembly.Parts.Count == 0 || assembly.Parts.Count > MaximumParts)
                throw new InvalidDataException("Сборка должна содержать от 1 до 2500 деталей.");

            var index = assembly.Parts.ToDictionary(part => part.Id);
            var entry = new Entry
            {
                version = Version,
                name = name,
                savedUtcTicks = DateTime.UtcNow.Ticks,
                parts = assembly.Parts.Select(part => new SavedPart(part)).ToArray(),
                connections = assembly.Connections.Select(link => new SavedLink(link, index)).ToArray()
            };
            string json = JsonUtility.ToJson(entry);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumFileBytes)
                throw new InvalidDataException("Сохранение превышает 16 МБ.");
            Directory.CreateDirectory(directory);
            // Each save is a new snapshot. Only the completed rename makes it visible to the catalogue.
            string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + Extension);
            Write(path, json);
            entry.FilePath = path;
            return entry;
        }

        internal void Rename(Entry entry, string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 80) throw new InvalidDataException("Введите название модуля.");
            string old = entry.name;
            entry.name = name;
            try { Write(entry.FilePath, JsonUtility.ToJson(entry), true); }
            catch { entry.name = old; throw; }
        }

        internal void Delete(Entry entry) => File.Delete(entry.FilePath);

        static void Write(string path, string json, bool replace = false)
        {
            string staging = path + ".tmp";
            try
            {
                File.WriteAllText(staging, json);
                if (replace) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }

        static bool Finite(Vector3 point) =>
            float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z);
        static bool Finite(Quaternion orientation) =>
            float.IsFinite(orientation.x) && float.IsFinite(orientation.y) && float.IsFinite(orientation.z) &&
            float.IsFinite(orientation.w) && Mathf.Abs(Quaternion.Dot(orientation, orientation) - 1) < .002f;
    }
}
