using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace BrickShift
{
    [Serializable] internal sealed class ArticulatedSpec
    {
        public string kind, name, format, category;
        public bool seated;
        public Segment[] segments;

        [Serializable] internal sealed class Segment
        {
            public ImportedPartCatalog.Item mesh;
            public string name, rgba;
            public int parent;
            public Vector3 position, pivot, rotation, axis;
            public Vector2 limits;
            public float grams;

            internal Quaternion Orientation => Quaternion.Euler(rotation);
            internal Color Tint(Color body) => string.IsNullOrEmpty(rgba) ? body :
                ImportedPartCatalog.Color(uint.Parse(rgba, NumberStyles.HexNumber, CultureInfo.InvariantCulture));

            internal Bounds LocalBounds
            {
                get
                {
                    Bounds bounds = mesh.bounds.Bounds;
                    Quaternion orientation = Orientation;
                    Vector3 size = Abs(orientation * Vector3.right) * bounds.size.x +
                        Abs(orientation * Vector3.up) * bounds.size.y +
                        Abs(orientation * Vector3.forward) * bounds.size.z;
                    return new Bounds(position + orientation * bounds.center, size);
                }
            }

            static Vector3 Abs(Vector3 p) => new(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z));
        }

        [Serializable] sealed class Catalogue { public ArticulatedSpec[] parts; }

        internal static void AppendTo(List<PartSpec> specs)
        {
            TextAsset asset = Resources.Load<TextAsset>("ImportedParts/Articulations");
            if (asset == null) return;
            foreach (ArticulatedSpec rig in JsonUtility.FromJson<Catalogue>(asset.text).parts)
            {
                if ((int)Enum.Parse<PartKind>(rig.kind) != specs.Count)
                    throw new InvalidOperationException($"Unexpected articulated part order: {rig.kind}.");
                specs.Add(new PartSpec(rig));
            }
        }

        internal bool InBranch(int index, int ancestor)
        {
            for (; index >= 0; index = segments[index].parent)
                if (index == ancestor) return true;
            return false;
        }

        internal Mount[] Mounts(Bounds bounds)
        {
            if (seated)
            {
                // In the seated pose, the stud recesses on the backs of the legs face down.
                Vector3 legRecess = Vector3.forward * (PartSpec.Stud * .9f);
                Vector3 legSpacing = Vector3.right * (PartSpec.Stud / 2);
                return new[]
                {
                    new Mount(Vector3.zero, Vector3.down, MountKind.Passenger, guide: Vector3.forward),
                    new Mount(legRecess - legSpacing, Vector3.down, MountKind.Socket),
                    new Mount(legRecess + legSpacing, Vector3.down, MountKind.Socket)
                };
            }
            if (category == "Figures")
                return new[]
                {
                    new Mount(Vector3.left * (PartSpec.Stud / 2), Vector3.down, MountKind.Socket),
                    new Mount(Vector3.right * (PartSpec.Stud / 2), Vector3.down, MountKind.Socket)
                };
            var mounts = new List<Mount>(16);
            for (int x = -3; x <= 3; x += 2)
            for (int z = -3; z <= 3; z += 2)
                mounts.Add(new Mount(new Vector3(x * PartSpec.Stud / 2, bounds.min.y, z * PartSpec.Stud / 2),
                    Vector3.down, MountKind.Socket));
            return mounts.ToArray();
        }
    }

    sealed class ArticulatedMember : MonoBehaviour
    {
        internal TestVehicle Vehicle;
        internal Rigidbody Body;
        internal Joint Joint;
        internal int Part;
        internal ArticulatedMember Parent;
        internal Collider[] Colliders;
        internal float Grams;

        void OnJointBreak(float _)
        {
            if (Vehicle != null) Vehicle.ReleaseArticulatedMember(this);
        }
    }
}
