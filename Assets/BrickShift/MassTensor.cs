using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    // A symmetric inertia tensor, in the same frame and units as its center.
    internal readonly struct MassTensor
    {
        internal readonly Vector3 Diagonal, Mixed;

        MassTensor(Vector3 diagonal, Vector3 mixed) => (Diagonal, Mixed) = (diagonal, mixed);
        internal static MassTensor Identity => new(Vector3.one, Vector3.zero);

        internal static MassTensor Box(Vector3 size) =>
            new(Moments(Vector3.Scale(size, size)) / 12, Vector3.zero);

        internal static MassTensor Cylinder(float length, float radius)
        {
            float spin = .5f * radius * radius;
            float radial = radius * radius / 4 + length * length / 12;
            return new MassTensor(new Vector3(spin, radial, radial), Vector3.zero);
        }

        internal static MassTensor FromVolumes(IReadOnlyList<Bounds> volumes, Bounds bounds, out Vector3 center)
        {
            static float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;

            float totalVolume = 0;
            Vector3 weightedCenter = Vector3.zero;
            foreach (Bounds volume in volumes)
            {
                float weight = Volume(volume);
                totalVolume += weight;
                weightedCenter += volume.center * weight;
            }
            if (totalVolume <= 0)
            {
                center = bounds.center;
                return Box(bounds.size);
            }

            center = weightedCenter / totalVolume;
            MassTensor inertia = default;
            foreach (Bounds volume in volumes)
                inertia += (Box(volume.size) + Offset(volume.center - center)) * (Volume(volume) / totalVolume);
            return inertia;
        }

        static Vector3 Moments(Vector3 square) => new(square.y + square.z, square.x + square.z, square.x + square.y);

        internal static MassTensor Offset(Vector3 arm) => new(Moments(Vector3.Scale(arm, arm)),
            -new Vector3(arm.x * arm.y, arm.x * arm.z, arm.y * arm.z));

        internal static MassTensor Along(Vector3 axis) =>
            new(Vector3.Scale(axis, axis), new Vector3(axis.x * axis.y, axis.x * axis.z, axis.y * axis.z));

        public static MassTensor operator +(MassTensor a, MassTensor b) => new(a.Diagonal + b.Diagonal, a.Mixed + b.Mixed);
        public static MassTensor operator -(MassTensor a, MassTensor b) => new(a.Diagonal - b.Diagonal, a.Mixed - b.Mixed);
        public static MassTensor operator *(MassTensor tensor, float scalar) => new(tensor.Diagonal * scalar, tensor.Mixed * scalar);

        Vector3 X => new(Diagonal.x, Mixed.x, Mixed.y);
        Vector3 Y => new(Mixed.x, Diagonal.y, Mixed.z);
        Vector3 Z => new(Mixed.y, Mixed.z, Diagonal.z);

        internal Vector3 Multiply(Vector3 v) =>
            new(Vector3.Dot(X, v), Vector3.Dot(Y, v), Vector3.Dot(Z, v));

        internal Vector3 Solve(Vector3 moment)
        {
            Vector3 x = X, y = Y, z = Z;
            Vector3 yz = Vector3.Cross(y, z);
            return new Vector3(Vector3.Dot(yz, moment), Vector3.Dot(Vector3.Cross(z, x), moment),
                Vector3.Dot(Vector3.Cross(x, y), moment)) / Vector3.Dot(x, yz);
        }

        MassTensor InFrame(Quaternion rotation)
        {
            Vector3 x = rotation * Vector3.right, y = rotation * Vector3.up, z = rotation * Vector3.forward;
            Vector3 tx = Multiply(x), ty = Multiply(y), tz = Multiply(z);
            return new MassTensor(new Vector3(Vector3.Dot(x, tx), Vector3.Dot(y, ty), Vector3.Dot(z, tz)),
                new Vector3(Vector3.Dot(y, tx), Vector3.Dot(z, tx), Vector3.Dot(z, ty)));
        }

        internal MassTensor Rotate(Quaternion rotation) => InFrame(Quaternion.Inverse(rotation));
        internal MassTensor ReflectX() => new(Diagonal, new Vector3(-Mixed.x, -Mixed.y, Mixed.z));

        internal void PrincipalAxes(out Vector3 moments, out Quaternion orientation)
        {
            // Jacobi rotations remove one product of inertia at a time.
            orientation = Quaternion.identity;
            MassTensor tensor = this;
            float tolerance = 1e-6f * Diagonal.magnitude;
            for (int step = 0; step < 12; step++)
            {
                Vector3 m = tensor.Mixed;
                Vector3 a = new(Mathf.Abs(m.x), Mathf.Abs(m.y), Mathf.Abs(m.z));
                if (Mathf.Max(a.x, Mathf.Max(a.y, a.z)) <= tolerance) break;
                Vector3 d = tensor.Diagonal;
                Quaternion rotation;
                if (a.x >= a.y && a.x >= a.z) rotation = Jacobi(m.x, d.x, d.y, Vector3.forward);
                else if (a.y >= a.z) rotation = Jacobi(m.y, d.z, d.x, Vector3.up);
                else rotation = Jacobi(m.z, d.y, d.z, Vector3.right);
                orientation = Quaternion.Normalize(orientation * rotation);
                tensor = InFrame(orientation);
            }
            moments = tensor.Diagonal;
        }

        static Quaternion Jacobi(float cross, float first, float second, Vector3 axis)
        {
            float difference = (first - second) * .5f;
            float tangent = cross / (difference + (difference < 0 ? -1 : 1) *
                Mathf.Sqrt(difference * difference + cross * cross));
            return Quaternion.AngleAxis(Mathf.Atan(tangent) * Mathf.Rad2Deg, axis);
        }
    }
}
