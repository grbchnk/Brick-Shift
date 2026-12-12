using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Rendering;

namespace BrickShift
{
    internal static class ImportedPartCatalog
    {
        const string ResourceRoot = "ImportedParts/";

        [Serializable] internal sealed class Volume
        {
            public Vector3 center, size;
            internal Bounds Bounds => new(center, size);
        }

        [Serializable] internal sealed class Item
        {
            public string id, officialName, name, category, mesh, rgba, massSource, metadataSource, brickLinkId, rebrickableId;
            public float massGrams;
            public Vector3 dimensionsMm, modelOrigin;
            public int modelAxis;
            public bool modelFrame;
            public Volume bounds, visualBounds;
            public Volume[] volumes;
            public RotaryJoint rotaryJoint;
            public bool wheel, rubber;
            public string tyreTread;
            internal uint MainColor => uint.Parse(rgba, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        [Serializable] internal sealed class RotaryJoint
        {
            public string kind, baseId, topId;
            public string[] mateIds;
            public Vector3 pivot, axis;
        }

        [Serializable] sealed class Alias { public string id, target; }
        [Serializable] sealed class CatalogFile { public Item[] parts, builtins; public Alias[] aliases; }
        [Serializable] sealed class MountFile { public ConnectionSet[] parts; }
        [Serializable] sealed class StockFile { public StockVisual[] parts; public Item stud, pin; }
        [Serializable] sealed class StockVisual
        {
            public string kind;
            public Item item;
            public int quarterTurns;
            public bool rebuildConnectors;
        }

        internal static Item StudVisual { get; private set; }
        internal static Item PinVisual { get; private set; }

        [Serializable] sealed class ConnectionSet { public string id; public Connection[] mounts; }
        [Serializable] sealed class Connection
        {
            public string kind, key;
            public Vector3 position, normal, guide;
            internal Mount Mount => new(position, normal, Enum.Parse<MountKind>(kind), key, guide);
        }

        internal static PartSpec[] Load(PartSpec[] builtins, Dictionary<string, PartKind> ids)
        {
            var specs = new List<PartSpec>(builtins);
            ArticulatedSpec.AppendTo(specs);
            PartSpec.AppendExtremeAxles(specs);
            TextAsset mapping = Resources.Load<TextAsset>(ResourceRoot + "Builtins");
            if (mapping != null)
            {
                foreach (string line in mapping.text.Trim().Split('\n'))
                {
                    string[] fields = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length < 2)
                        continue;
                    PartKind kind = Enum.Parse<PartKind>(fields[0]);
                    builtins[(int)kind].LDrawId = fields[1];
                    for (int i = 1; i < fields.Length; i++)
                        ids.Add(fields[i], kind);
                }
            }

            TextAsset catalog = Resources.Load<TextAsset>(ResourceRoot + "Catalog");
            TextAsset connections = Resources.Load<TextAsset>(ResourceRoot + "Connections");
            if (catalog == null || connections == null)
            {
                LoadStockVisuals(builtins);
                return specs.ToArray();
            }
            CatalogFile data = JsonUtility.FromJson<CatalogFile>(catalog.text);
            var mounts = new Dictionary<string, Mount[]>();
            foreach (ConnectionSet entry in JsonUtility.FromJson<MountFile>(connections.text).parts)
                mounts.Add(entry.id, Array.ConvertAll(entry.mounts, m => m.Mount));
            if (data.builtins != null)
                foreach (Item item in data.builtins)
                    if (ids.TryGetValue(item.id, out PartKind kind) && mounts.TryGetValue(item.id, out Mount[] attachmentPoints))
                        builtins[(int)kind].AlignBuiltinVisual(item, attachmentPoints);
            LoadStockVisuals(builtins);
            foreach (Item part in data.parts)
            {
                if (ids.ContainsKey(part.id))
                    continue;
                if (!mounts.TryGetValue(part.id, out Mount[] attachmentPoints))
                {
                    Debug.LogError($"Missing attachment points for LDraw part {part.id}");
                    continue;
                }
                ids.Add(part.id, (PartKind)specs.Count);
                specs.Add(new PartSpec(part, attachmentPoints));
            }
            foreach (Alias alias in data.aliases)
                if (ids.TryGetValue(alias.target, out PartKind kind))
                    ids.TryAdd(alias.id, kind);
            return specs.ToArray();
        }

        static void LoadStockVisuals(PartSpec[] builtins)
        {
            TextAsset asset = Resources.Load<TextAsset>(ResourceRoot + "StockVisuals");
            StudVisual = PinVisual = null;
            if (asset == null)
                return;
            StockFile stock = JsonUtility.FromJson<StockFile>(asset.text);
            StudVisual = stock.stud;
            PinVisual = stock.pin;
            foreach (StockVisual visual in stock.parts)
            {
                PartSpec part = builtins[(int)Enum.Parse<PartKind>(visual.kind)];
                if (!part.UsesLDrawGeometry)
                    part.FitStockVisual(visual.item, visual.quarterTurns, visual.rebuildConnectors);
            }
        }

        internal static (Mesh Mesh, uint[] Colors) ReadMesh(Item part, bool keepReadable = false, bool? turntableTop = null)
        {
            TextAsset asset = Resources.Load<TextAsset>(ResourceRoot + part.mesh);
            if (asset == null)
                throw new InvalidDataException($"Missing geometry for LDraw part {part.id}");
            using var memory = new MemoryStream(asset.bytes, writable: false);
            using var gzip = new GZipStream(memory, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            int vertexCount = reader.ReadInt32();
            int materialCount = reader.ReadInt32();
            var vertices = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                vertices[i] = ReadVector(reader);
                _ = ReadVector(reader);
            }

            var colors = new uint[materialCount];
            var surfaces = new int[materialCount][];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = reader.ReadUInt32();
                var indices = new int[reader.ReadInt32()];
                for (int j = 0; j < indices.Length; j++) indices[j] = reader.ReadInt32();
                if (turntableTop.HasValue)
                {
                    // The 61485c01 import has one material. The stationary lower plate
                    // ends at y=0, with its concentric bearing rising half a plate.
                    int used = 0;
                    for (int j = 0; j < indices.Length; j += 3)
                    {
                        Vector3 a = vertices[indices[j]], b = vertices[indices[j+1]], c = vertices[indices[j+2]];
                        bool top = Mathf.Max(a.y, Mathf.Max(b.y, c.y)) > PartSpec.Plate * .51f;
                        if (top != turntableTop.Value) continue;
                        for (int k = 0; k < 3; k++) indices[used++] = indices[j+k];
                    }
                    Array.Resize(ref indices, used);
                }
                surfaces[i] = indices;
            }
            uint main = part.MainColor;
            return (CadSurfaceFinish.Build($"{part.id}.dat", vertices, surfaces, colors,
                main != 0 && (main & 255) < 255, keepReadable), colors);
        }

        static Vector3 ReadVector(BinaryReader reader) =>
            new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        internal static Color32 Color(uint rgba) =>
            new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
    }
}
