using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    // One non-interactive mesh per batch. Kept below the HUD and above the 3D model.
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class WorkshopConnections : MaskableGraphic
    {
        internal readonly struct Mark
        {
            internal readonly Vector2 Point, Direction;
            internal readonly Color Tint;
            internal readonly bool Bridge, Free;
            internal readonly int Index;

            internal Mark(Vector2 point, Vector2 direction, Color tint, bool bridge, bool free, int index)
            {
                Point = point;
                Direction = direction;
                Tint = tint;
                Bridge = bridge;
                Free = free;
                Index = index;
            }
        }

        internal readonly List<Mark> Marks = new();
        internal const int Batch = 2000;
        internal bool Detailed;
        internal int Hover = -1;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            foreach (var mark in Marks)
            {
                Vector2 p = mark.Point;
                Vector2 along = mark.Direction;
                Vector2 across = new(-along.y, along.x);
                Color ink = WorkshopPalette.Ink;
                bool detail = Detailed || mark.Index == Hover;
                if (detail && along != Vector2.zero)
                {
                    Quad(p, p + 12 * along, 1.6f, ink);
                    Quad(p + 8 * along - 3 * across, p + 13 * along, 1, ink);
                    Quad(p + 8 * along + 3 * across, p + 13 * along, 1, ink);
                }
                if (mark.Index == Hover) Square(9, WorkshopPalette.Gold);
                if (mark.Bridge) Square(detail ? 7 : 4.5f, Color.white);
                Square(detail ? 5 : 3.2f, ink);
                Square(detail ? 3.6f : 2.3f, mark.Tint);
                if (mark.Free) Square(detail ? 2 : 1.3f, Color.white);

                void Square(float radius, Color tint) =>
                    Quad(p - Vector2.right * radius, p + Vector2.right * radius, radius, tint);
            }

            void Quad(Vector2 a, Vector2 b, float radius, Color tint)
            {
                Vector2 normal = Vector2.Perpendicular((b - a).normalized) * radius;
                int start = mesh.currentVertCount;
                mesh.AddVert(a - normal, tint, Vector2.zero);
                mesh.AddVert(a + normal, tint, Vector2.zero);
                mesh.AddVert(b + normal, tint, Vector2.zero);
                mesh.AddVert(b - normal, tint, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
}
