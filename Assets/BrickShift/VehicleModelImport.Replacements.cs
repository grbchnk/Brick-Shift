using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BrickShift
{
    internal sealed partial class VehicleModelImport
    {
        [Serializable] sealed class SizeFile { public Footprint[] sizes; }
        [Serializable] sealed class Footprint
        {
            public string id;
            public int width, depth, layers;
            public bool tile;
        }

        static Dictionary<string, Footprint> footprints;
        static readonly Regex Variant = new(@"^(\d+[a-z]?)(?:p[a-z0-9]+|d\d+)$", RegexOptions.IgnoreCase);

        int RestoreMissing(bool replaceOptional)
        {
            if (missing.Count == 0) return 0;
            footprints ??= JsonUtility.FromJson<SizeFile>(
                Resources.Load<TextAsset>("ImportedParts/ReplacementSizes").text)
                .sizes.ToDictionary(size => size.id, StringComparer.OrdinalIgnoreCase);

            int originalCount = parts.Count;
            var groups = new List<List<int>>();
            var hubs = parts.Where(part => part.IsWheel)
                .SelectMany(part => Enumerable.Range(0, part.Spec.Mounts.Count)
                    .Select(index => (part.Id, Mount: part.WorldMount(index))))
                .Where(hub => hub.Mount.Kind == MountKind.WheelHub).ToArray();
            foreach (var item in missing)
            {
                if (!item.Name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)) continue;
                string id = item.Name[..^4];
                Match variant = Variant.Match(id);
                string basis = variant.Success ? variant.Groups[1].Value : id;
                var additions = new List<VehiclePart>();
                if (variant.Success && PartSpec.TryFindLDraw(basis, out PartKind kind) &&
                    PartSpec.Catalog[(int)kind].TryModelFrame(out Vector3 origin, out Quaternion frame))
                {
                    Quaternion orientation = Rotation(item.Pose) * Quaternion.Inverse(frame);
                    Vector3 position = Convert(item.Pose.GetColumn(3)) * Ldu - orientation * origin;
                    additions.Add(new VehiclePart(parts.Count + 1, kind, position, orientation,
                        WheelRole.Automatic, importedColor: item.Color));
                }
                else
                {
                    Vector3 top = Convert(item.Pose.GetColumn(3)) * Ldu;
                    var nearby = hubs.Where(hub => (hub.Mount.Position - top).sqrMagnitude < 4).ToArray();
                    if (nearby.Length >= 2 && TryAxle(top, Rotation(item.Pose), nearby, item.Color, out var axle))
                        additions.Add(axle);
                    else
                    {
                        Quaternion rotation = Rotation(item.Pose);
                        if (!footprints.TryGetValue(basis, out var size))
                            size = InferGap(top, rotation);
                        if (size == null) continue;
                        additions = FillFootprint(size, top, rotation, item.Color);
                    }
                }
                if (additions.Count == 0 || additions.Any(part => !ReplacementFits(part))) continue;
                if (parts.Count + additions.Count > VehicleLibrary.MaximumParts)
                    throw new InvalidDataException("С заменами модель превышает лимит в 2500 деталей.");
                parts.AddRange(additions);
                groups.Add(additions.Select(part => part.Id).ToList());
            }
            if (groups.Count == 0) return 0;

            SeatWheels(parts);
            var neighbors = parts.ToDictionary(part => part.Id, _ => new List<int>());
            foreach (var link in VehicleAssembly.FindPlacedConnections(parts))
            {
                neighbors[link.PartA].Add(link.PartB);
                neighbors[link.PartB].Add(link.PartA);
            }

            // Only remove a group if every recognized part can still reach
            // the original assembly. This also handles chains and parallel paths.
            var removed = new HashSet<int>();
            HashSet<int> Reachable()
            {
                var reached = new HashSet<int> { 1 };
                var queue = new Queue<int>();
                queue.Enqueue(1);
                while (queue.TryDequeue(out int id))
                    foreach (int next in neighbors[id])
                        if (!removed.Contains(next) && reached.Add(next)) queue.Enqueue(next);
                return reached;
            }

            if (originalCount > 0 && !replaceOptional)
            {
                foreach (var group in groups.AsEnumerable().Reverse())
                {
                    if (group.Any(id => parts[id - 1].IsWheel)) continue;
                    removed.UnionWith(group);
                    var remaining = Reachable();
                    if (remaining.Count(id => id <= originalCount) < originalCount)
                        removed.ExceptWith(group);
                }
            }
            var connected = Reachable();
            if (originalCount > 0)
                foreach (var group in groups)
                    if (group.All(id => !connected.Contains(id)) && !group.Any(id => parts[id - 1].IsWheel))
                        removed.UnionWith(group);
            parts.RemoveAll(part => removed.Contains(part.Id));
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Id != i + 1) parts[i] = parts[i].WithId(i + 1);
            return groups.Count(group => !removed.Contains(group[0]));
        }

        bool TryAxle(Vector3 top, Quaternion rotation, (int Id, Mount Mount)[] hubs,
            Color32? color, out VehiclePart axle)
        {
            axle = null;
            float best = float.PositiveInfinity;
            foreach (string id in new[] { "4600", "6157", "2926" })
            {
                if (!PartSpec.TryFindLDraw(id, out var kind) ||
                    !PartSpec.Catalog[(int)kind].TryModelFrame(out var origin, out var frame)) continue;
                Quaternion turn = rotation * Quaternion.Inverse(frame);
                var candidate = new VehiclePart(parts.Count + 1, kind, top - turn * origin, turn,
                    WheelRole.Free, importedColor: color);
                var matched = new HashSet<int>();
                float cost = 0;
                for (int i = 0; i < candidate.Spec.Mounts.Count; i++)
                {
                    Mount pin = candidate.WorldMount(i);
                    if (pin.Kind != MountKind.AxlePin) continue;
                    var closest = hubs.Where(hub => !matched.Contains(hub.Id) &&
                            hub.Mount.Faces(pin, Quaternion.identity))
                        .Select(hub => (hub.Id, Offset: hub.Mount.Position - pin.Position))
                        .Where(hub => hub.Offset.sqrMagnitude < PartSpec.PinReach * PartSpec.PinReach &&
                            Vector3.ProjectOnPlane(hub.Offset, pin.Normal).sqrMagnitude <= Ldu * Ldu)
                        .OrderBy(hub => hub.Offset.sqrMagnitude).FirstOrDefault();
                    if (closest.Id == 0) continue;
                    matched.Add(closest.Id);
                    cost += closest.Offset.sqrMagnitude;
                }
                if (matched.Count != 2 || cost >= best || !ReplacementFits(candidate)) continue;
                best = cost;
                axle = candidate;
            }
            return axle != null;
        }

        bool ReplacementFits(VehiclePart candidate)
        {
            if (VehicleAssembly.Fits(candidate, parts)) return true;
            if (candidate.Spec.Shape != PartShape.Axle) return false;
            // Recesses in stepped holders may be covered by their simplified
            // boxes. Only exempt neighbors with an exact mating stud/socket.
            var nearby = parts.Where(part => part.Bounds.Intersects(candidate.Bounds)).ToList();
            nearby.Add(candidate);
            var mates = new HashSet<int>();
            foreach (var link in VehicleAssembly.FindPlacedConnections(nearby))
            {
                if (!link.Touches(candidate.Id)) continue;
                int index = link.PartA == candidate.Id ? link.MountA : link.MountB;
                if (candidate.Spec.Mounts[index].Kind is MountKind.Stud or MountKind.Socket)
                    mates.Add(link.PartA == candidate.Id ? link.PartB : link.PartA);
            }
            return mates.Count > 0 && VehicleAssembly.Fits(candidate, parts.Where(p => !mates.Contains(p.Id)).ToList());
        }

        // For an unknown DAT only infer a support between two facing seats.
        // LDraw's origin for ordinary plates and bricks is the top stud plane.
        Footprint InferGap(Vector3 top, Quaternion rotation)
        {
            Vector3 up = rotation * Vector3.up;
            bool socket = false;
            int layers = int.MaxValue;
            foreach (VehiclePart part in parts)
            {
                if (part.Bounds.SqrDistance(top) > 4) continue;
                for (int i = 0; i < part.Spec.Mounts.Count; i++)
                {
                    Mount mount = part.WorldMount(i);
                    Vector3 delta = top - mount.Position;
                    if (mount.Kind == MountKind.Socket && Vector3.Dot(mount.Normal, up) < -.999f &&
                        delta.sqrMagnitude < .000004f) socket = true;
                    if (mount.Kind != MountKind.Stud || Vector3.Dot(mount.Normal, up) < .999f) continue;
                    int height = Mathf.RoundToInt(Vector3.Dot(delta, up) / PartSpec.Plate);
                    if (height is >= 1 and <= 9 && (delta - height * PartSpec.Plate * up).sqrMagnitude < .000004f)
                        layers = Mathf.Min(height, layers);
                }
            }
            return socket && layers != int.MaxValue ? new Footprint { width = 1, depth = 1, layers = layers } : null;
        }

        List<VehiclePart> FillFootprint(Footprint size, Vector3 top, Quaternion rotation, Color32? color)
        {
            var result = new List<VehiclePart>();
            int depth = size.depth;
            int width = size.width;
            if (depth > width)
            {
                (depth, width) = (width, depth);
                rotation *= Quaternion.AngleAxis(90, Vector3.up);
            }
            for (int layer = 0; layer < size.layers;)
            {
                int height = size.layers - layer >= 3 && !size.tile ? 3 : 1;
                for (int row = 0; row < depth;)
                {
                    int rows = depth - row >= 2 && width >= 2 ? 2 : 1;
                    for (int column = 0; column < width;)
                    {
                        int run = Mathf.Min(width - column, rows == 2 ? 4 : 6);
                        if (run == 5) run = 4;
                        PartKind kind = BlockKind(height, rows, ref run, size.tile && layer == 0);
                        Vector3 offset = new((column + (run - width) * .5f) * PartSpec.Stud,
                            -(layer + height * .5f) * PartSpec.Plate,
                            (row + (rows - depth) * .5f) * PartSpec.Stud);
                        Quaternion turn = run > rows ? Quaternion.AngleAxis(90, Vector3.up) : Quaternion.identity;
                        result.Add(new VehiclePart(parts.Count + result.Count + 1, kind, top + rotation * offset,
                            rotation * turn, WheelRole.Free, importedColor: color));
                        column += run;
                    }
                    row += rows;
                }
                layer += height;
            }
            return result;
        }

        static PartKind BlockKind(int height, int rows, ref int run, bool tile)
        {
            if (tile)
            {
                run = rows == 2 ? Math.Min(run, 2) : run >= 4 ? 4 : Math.Min(run, 2);
                return (rows, run) switch
                {
                    (2, 2) => PartKind.Tile22, (1, 4) => PartKind.Tile14,
                    (1, 1) => PartKind.Tile11, _ => PartKind.Tile12
                };
            }
            return (rows, run) switch
            {
                (1, 1) => height == 3 ? PartKind.Brick : PartKind.Plate11,
                (1, 2) or (2, 1) => height == 3 ? PartKind.Beam : PartKind.Plate12,
                (1, 3) => height == 3 ? PartKind.Brick13 : PartKind.Plate13,
                (1, 4) => height == 3 ? PartKind.Brick14 : PartKind.Plate14,
                (1, 6) => height == 3 ? PartKind.Brick16 : PartKind.Plate16,
                (2, 2) => height == 3 ? PartKind.Brick22 : PartKind.Plate22,
                (2, 3) => height == 3 ? PartKind.Brick23 : PartKind.Plate23,
                _ => height == 3 ? PartKind.Brick24 : PartKind.Plate24
            };
        }
    }
}
