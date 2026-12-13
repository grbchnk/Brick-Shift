using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace BrickShift
{
    internal enum ToolIcon { Rotate, Copy, Move, Remove, Steering, Drive, Reverse, Undo, Redo, Flip, Folder, Mass, Ruler, Check, Hide, Isolate, Layers }

    internal sealed class WorkshopHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public System.Action<Vector2> Enter;
        public System.Action Exit;

        public void OnPointerEnter(PointerEventData eventData) => Enter?.Invoke(eventData.position);
        public void OnPointerExit(PointerEventData eventData) => Exit?.Invoke();
    }

    internal sealed class WorkshopToolIcon : RawImage
    {
        const int Resolution = 64;
        Texture2D drawing;

        public void SetShape(ToolIcon shape)
        {
            var pixels = new Color32[Resolution * Resolution];
            switch (shape)
            {
                case ToolIcon.Hide:
                case ToolIcon.Isolate:
                    Path(pixels, new(.08f,.50f), new(.26f,.70f), new(.50f,.78f), new(.74f,.70f),
                        new(.92f,.50f), new(.74f,.30f), new(.50f,.22f), new(.26f,.30f), new(.08f,.50f));
                    Arc(pixels, new(.5f,.5f), .13f, 0, 360);
                    if (shape == ToolIcon.Hide) Line(pixels, new(.15f,.87f), new(.85f,.13f));
                    break;
                case ToolIcon.Layers:
                    Path(pixels, new(.08f,.63f), new(.5f,.86f), new(.92f,.63f), new(.5f,.40f), new(.08f,.63f));
                    Path(pixels, new(.08f,.39f), new(.5f,.16f), new(.92f,.39f));
                    break;
                case ToolIcon.Check:
                    Path(pixels, new(.20f,.49f), new(.42f,.27f), new(.81f,.72f));
                    break;
                case ToolIcon.Ruler:
                    Path(pixels, new(.08f,.29f), new(.08f,.71f), new(.92f,.71f),
                        new(.92f,.29f), new(.08f,.29f));
                    for (int tick = 1; tick <= 5; tick++)
                    {
                        float x = .08f + tick * .14f;
                        Line(pixels, new(x,.71f), new(x, tick % 2 == 0 ? .48f : .57f));
                    }
                    break;
                case ToolIcon.Mass:
                    Arc(pixels, new(.50f, .73f), .13f, 0, 360);
                    Path(pixels, new(.29f,.60f), new(.71f,.60f), new(.84f,.17f),
                        new(.16f,.17f), new(.29f,.60f));
                    break;
                case ToolIcon.Folder:
                    Path(pixels, new(.13f,.24f), new(.13f,.76f), new(.40f,.76f), new(.51f,.64f),
                        new(.87f,.64f), new(.87f,.24f), new(.13f,.24f));
                    break;
                case ToolIcon.Undo:
                    Path(pixels, new(.44f,.77f), new(.15f,.5f), new(.44f,.23f));
                    Line(pixels, new(.15f,.5f), new(.85f,.5f));
                    break;
                case ToolIcon.Redo:
                    Path(pixels, new(.56f,.77f), new(.85f,.5f), new(.56f,.23f));
                    Line(pixels, new(.85f,.5f), new(.15f,.5f));
                    break;
                case ToolIcon.Rotate:
                    Arc(pixels, new Vector2(.48f, .49f), .30f, 35, 310);
                    Path(pixels, new(.87f,.82f), new(.87f,.57f), new(.64f,.60f));
                    break;
                case ToolIcon.Copy:
                    Path(pixels, new(.34f,.65f), new(.34f,.83f), new(.82f,.83f), new(.82f,.35f), new(.66f,.35f));
                    Path(pixels, new(.17f,.17f), new(.17f,.67f), new(.66f,.67f), new(.66f,.17f), new(.17f,.17f));
                    break;
                case ToolIcon.Flip:
                    Path(pixels, new(.17f,.26f), new(.45f,.26f), new(.45f,.75f), new(.17f,.26f));
                    Path(pixels, new(.83f,.75f), new(.55f,.75f), new(.55f,.26f), new(.83f,.75f));
                    break;
                case ToolIcon.Move:
                    Path(pixels, new(.5f,.14f), new(.5f,.86f), new(.33f,.69f));
                    Line(pixels, new(.5f,.86f), new(.67f,.69f));
                    Path(pixels, new(.17f,.47f), new(.17f,.15f), new(.83f,.15f), new(.83f,.47f));
                    break;
                case ToolIcon.Remove:
                    Path(pixels, new(.25f,.69f), new(.30f,.17f), new(.70f,.17f), new(.75f,.69f));
                    Path(pixels, new(.37f,.73f), new(.37f,.85f), new(.63f,.85f), new(.63f,.73f));
                    Line(pixels, new(.16f,.69f), new(.84f,.69f));
                    Line(pixels, new(.43f,.57f), new(.43f,.30f));
                    Line(pixels, new(.57f,.57f), new(.57f,.30f));
                    break;
                case ToolIcon.Steering:
                    Arc(pixels, new(.5f,.5f), .34f, 0, 360);
                    Path(pixels, new(.19f,.60f), new(.50f,.46f), new(.81f,.60f));
                    Line(pixels, new(.5f,.16f), new(.5f,.46f));
                    break;
                case ToolIcon.Drive:
                    Path(pixels, new(.53f,.89f), new(.22f,.44f), new(.47f,.44f), new(.40f,.12f),
                        new(.80f,.58f), new(.54f,.58f), new(.53f,.89f));
                    break;
                case ToolIcon.Reverse:
                    Path(pixels, new(.17f,.65f), new(.83f,.65f), new(.67f,.81f));
                    Line(pixels, new(.83f,.65f), new(.67f,.49f));
                    Path(pixels, new(.83f,.34f), new(.17f,.34f), new(.33f,.18f));
                    Line(pixels, new(.17f,.34f), new(.33f,.50f));
                    break;
            }
            if (drawing != null) Destroy(drawing);
            drawing = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            drawing.SetPixels32(pixels);
            drawing.Apply(false, true);
            texture = drawing;
        }

        protected override void OnDestroy()
        {
            if (drawing != null) Destroy(drawing);
            base.OnDestroy();
        }

        static void Arc(Color32[] pixels, Vector2 center, float radius, float from, float to)
        {
            Vector2 previous = center + Direction(from) * radius;
            for (int step = 1; step <= 20; step++)
            {
                Vector2 next = center + Direction(Mathf.Lerp(from, to, step / 20f)) * radius;
                Line(pixels, previous, next);
                previous = next;
            }
        }

        static Vector2 Direction(float degrees) =>
            new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        static void Path(Color32[] pixels, params Vector2[] points)
        {
            for (int i = 1; i < points.Length; i++) Line(pixels, points[i - 1], points[i]);
        }

        static void Line(Color32[] pixels, Vector2 a, Vector2 b)
        {
            Vector2 start = a * Resolution;
            Vector2 end = b * Resolution;
            Vector2 delta = end - start;
            float lengthSquared = delta.sqrMagnitude;
            if (lengthSquared < .001f) return;
            const float edge = 2.9f;
            for (int y = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.y, end.y) - edge));
                 y < Mathf.Min(Resolution, Mathf.CeilToInt(Mathf.Max(start.y, end.y) + edge)); y++)
            for (int x = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.x, end.x) - edge));
                 x < Mathf.Min(Resolution, Mathf.CeilToInt(Mathf.Max(start.x, end.x) + edge)); x++)
            {
                var point = new Vector2(x + .5f, y + .5f);
                float t = Mathf.Clamp01(Vector2.Dot(point - start, delta) / lengthSquared);
                byte coverage = (byte)(255 * Mathf.Clamp01(edge - Vector2.Distance(point, start + t * delta)));
                int index = y * Resolution + x;
                if (coverage > pixels[index].a) pixels[index] = new Color32(255, 255, 255, coverage);
            }
        }
    }
}

