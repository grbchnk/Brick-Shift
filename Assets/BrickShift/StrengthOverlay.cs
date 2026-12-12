using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class StrengthOverlay : MaskableGraphic
    {
        static readonly Color32 Failed = new(255, 95, 63, 235);
        static readonly Color32 Selected = new(255, 222, 79, 255);
        static readonly Color32 Weakened = new(255, 151, 42, 255);
        static readonly Color32 Recovered = new(109, 238, 128, 255);
        static readonly Color32 Outline = new(30, 26, 22, 255);
        static readonly Vector2[] Corners = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
        Camera view;
        IReadOnlyList<TestVehicle.BrokenMount> broken;
        IReadOnlyList<TestVehicle.RecoveringMount> recovering;
        Vector3? point, tail;
        bool hasMarkers;

        public void Draw(Camera camera, IReadOnlyList<TestVehicle.BrokenMount> mounts,
            IReadOnlyList<TestVehicle.RecoveringMount> recovery, Vector3? target, Vector3? start)
        {
            bool hadMarkers = hasMarkers;
            (view, broken, recovering, point, tail) = (camera, mounts, recovery, target, start);
            hasMarkers = point.HasValue || mounts.Count > 0 || recovery.Count > 0;
            if (hadMarkers || hasMarkers) SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (view == null) return;
            foreach (TestVehicle.BrokenMount mount in broken)
            {
                if (mount.A == null || mount.B == null) continue;
                if (Project(mount.A.TransformPoint(mount.PointA), out Vector2 a)) Marker(mesh, a, 4, Failed);
                if (Project(mount.B.TransformPoint(mount.PointB), out Vector2 b)) Marker(mesh, b, 4, Failed);
                if (mesh.currentVertCount >= 60000) break;
            }
            foreach (TestVehicle.RecoveringMount mount in recovering)
            {
                if (mesh.currentVertCount >= 60000) break;
                if (mount.Part == null || !Project(mount.Part.TransformPoint(mount.LocalPoint), out Vector2 position))
                    continue;
                float progress = mount.Recovery;
                Color32 color = progress < .33f ? Color32.Lerp(Weakened, Selected, Mathf.InverseLerp(0, .33f, progress)) :
                    Color32.Lerp(Selected, Recovered, Mathf.InverseLerp(.65f, .9f, progress));
                if (!mount.Opening)
                    color.a = (byte)(255 * (1 - Mathf.InverseLerp(.85f, 1, progress)));
                RingMarker(mesh, position, color);
            }
            if (!point.HasValue || !Project(point.Value, out Vector2 end)) return;
            Marker(mesh, end, 7, Outline);
            Marker(mesh, end, 4, Selected);
            if (!tail.HasValue || !Project(tail.Value, out Vector2 start, clampToView: true)) return;
            Vector2 pull = start - end;
            float length = pull.magnitude;
            if (length < 1.5f) return;
            Vector2 back = pull / length;
            Vector2 side = new(-back.y, back.x);
            start = end + back * Mathf.Max(30, length);
            Vector2 neck = end + back * 16;
            Line(mesh, start + back * 2, neck, 5, Outline);
            ArrowHead(mesh, end - back * 3, neck + back * 2, side, 12, Outline);
            Line(mesh, start, neck, 2.5f, Selected);
            ArrowHead(mesh, end, neck, side, 8, Selected);
        }

        bool Project(Vector3 world, out Vector2 point, bool clampToView = false)
        {
            Vector3 screen = view.WorldToScreenPoint(world);
            point = default;
            if (screen.z <= view.nearClipPlane) return false;
            float top = Screen.height - 70 * canvas.scaleFactor;
            if (clampToView)
            {
                screen.x = Mathf.Clamp(screen.x, 0, Screen.width);
                screen.y = Mathf.Clamp(screen.y, 0, top);
            }
            return screen.x >= 0 && screen.x <= Screen.width && screen.y >= 0 && screen.y <= top &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, null, out point);
        }

        static void Marker(VertexHelper mesh, Vector2 center, float radius, Color32 color)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(center + Vector2.up * radius, color, Vector2.zero);
            mesh.AddVert(center + Vector2.right * radius, color, Vector2.zero);
            mesh.AddVert(center + Vector2.down * radius, color, Vector2.zero);
            mesh.AddVert(center + Vector2.left * radius, color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        static void RingMarker(VertexHelper mesh, Vector2 center, Color32 color)
        {
            int first = mesh.currentVertCount;
            foreach (Vector2 corner in Corners)
            {
                mesh.AddVert(center + corner * 6, color, Vector2.zero);
                mesh.AddVert(center + corner * 3, color, Vector2.zero);
            }
            for (int i = 0; i < Corners.Length; i++)
            {
                int outer = first + i * 2;
                int next = first + ((i + 1) % Corners.Length) * 2;
                mesh.AddTriangle(outer, next, next + 1);
                mesh.AddTriangle(outer, next + 1, outer + 1);
            }
        }

        static void ArrowHead(VertexHelper mesh, Vector2 tip, Vector2 neck, Vector2 side, float width, Color32 color)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(tip, color, Vector2.zero);
            mesh.AddVert(neck + side * width, color, Vector2.zero);
            mesh.AddVert(neck - side * width, color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
        }

        static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float halfWidth, Color32 color)
        {
            Vector2 arm = (b - a).normalized;
            Vector2 normal = new Vector2(-arm.y, arm.x) * halfWidth;
            int i = mesh.currentVertCount;
            mesh.AddVert(a + normal, color, Vector2.zero);
            mesh.AddVert(b + normal, color, Vector2.zero);
            mesh.AddVert(b - normal, color, Vector2.zero);
            mesh.AddVert(a - normal, color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
