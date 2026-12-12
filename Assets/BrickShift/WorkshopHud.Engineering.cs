using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        RectTransform engineeringPanel, linkCanvas;
        Button engineeringButton, strengthTab, linkTab, freeToggle;
        readonly int[] gravitySteps = { 1, 5, 10, 20 };
        readonly Button[] gravityButtons = new Button[4];
        Text surveySummary, surveyDetail, surveyHint, modelLabel;
        Texture2D strengthRamp;
        readonly List<WorkshopConnections> batches = new();
        readonly List<(Vector3 Point, Vector3 Normal, int Edge, int Part, int Mount)> points = new();
        readonly Dictionary<int, VehiclePart> inspected = new();
        VehicleStrength.Survey report;
        string overview;
        bool showFree, projectDirty;
        Matrix4x4 lastProjectionMatrix;
        Vector2 lastCanvas, lastPointer;
        int hoverMark = -1;

        internal float EngineeringFraction => game.Engineering ?
            Mathf.Min(.34f, (12 - engineeringPanel.anchoredPosition.x) * canvas.scaleFactor / Mathf.Max(1, Screen.width)) : 0;

        void CreateEngineering()
        {
            linkCanvas = MakeRect(root, "Workshop connections", TopLeft, 0, 0, 0, 0);
            linkCanvas.anchorMin = BottomLeft;
            linkCanvas.anchorMax = TopRight;
            linkCanvas.SetAsFirstSibling();
            engineeringButton = Action(root, "Инженерия   E", TopRight, -274, -HeaderHeight - 10, 158, 32,
                game.ToggleEngineering, 15);
            BindHover(engineeringButton.gameObject, "Инженерный режим  E");
            engineeringPanel = Block(root, "Engineering", TopRight, -425, -HeaderHeight - 48, 281, 312, WorkshopPalette.Panel);
            strengthTab = Action(engineeringPanel, "Прочность", TopLeft, 10, -10, 126, 32,
                () => game.SetInspection(false, game.TestGravity), 15);
            linkTab = Action(engineeringPanel, "Соединения", TopLeft, 143, -10, 128, 32,
                () => game.SetInspection(true, game.TestGravity), 15);
            modelLabel = Label(engineeringPanel, "", TopLeft, 12, -48, 257, 21, 14, WorkshopPalette.Muted);
            for (int i = 0; i < gravitySteps.Length; i++)
            {
                int gravity = gravitySteps[i];
                gravityButtons[i] = Action(engineeringPanel, gravity + " g", TopLeft, 11 + i * 66, -73, 60, 27,
                    () => game.SetInspection(game.LinkView, gravity), 14);
            }
            strengthRamp = new Texture2D(256, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            for (int i = 0; i < 256; i++) strengthRamp.SetPixel(i, 0, BrickShiftGame.LoadColor(i / 255f));
            strengthRamp.Apply(false, true);
            Picture(engineeringPanel, "Load scale", TopLeft, 11, -110, 259, 9).texture = strengthRamp;
            for (int i = 0; i <= 4; i++)
                Label(engineeringPanel, i * 25 + "%", TopLeft, Mathf.Clamp(11 + i * 64.75f - 19, 10, 233),
                    -120, 38, 20, 12, WorkshopPalette.Ink, i == 0 ? TextAnchor.MiddleLeft :
                    i == 4 ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter);
            surveySummary = Label(engineeringPanel, "", TopLeft, 12, -145, 258, 46, 14, WorkshopPalette.Ink, TextAnchor.UpperLeft, true);
            surveyDetail = Label(engineeringPanel, "", TopLeft, 12, -191, 258, 63, 13, WorkshopPalette.Ink, TextAnchor.UpperLeft);
            surveyHint = Label(engineeringPanel, "", TopLeft, 12, -252, 258, 54, 13, WorkshopPalette.Muted, TextAnchor.UpperLeft);
            freeToggle = Action(engineeringPanel, "Свободные крепления", TopLeft, 10, -273, 261, 29, () =>
            {
                showFree = !showFree;
                game.SetInspection(true, game.TestGravity);
            }, 14);
            RefreshEngineering();
        }

        internal void RefreshEngineering()
        {
            bool workshop = game.Runner == null;
            bool open = workshop && game.Engineering;
            engineeringButton.gameObject.SetActive(workshop);
            engineeringPanel.gameObject.SetActive(open);
            linkCanvas.gameObject.SetActive(open && game.LinkView && game.Held == null);
            Tint(engineeringButton, open ? WorkshopPalette.Gold : WorkshopPalette.Panel);
            if (!open) return;
            Tint(strengthTab, game.LinkView ? WorkshopPalette.Tile : WorkshopPalette.Gold);
            Tint(linkTab, game.LinkView ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            for (int i = 0; i < gravitySteps.Length; i++)
                Tint(gravityButtons[i], gravitySteps[i] == game.TestGravity ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            freeToggle.gameObject.SetActive(game.LinkView);
            Tint(freeToggle, showFree ? WorkshopPalette.Gold : WorkshopPalette.Tile);
            surveyHint.text = game.LinkView ? "Белая рамка — связь без обхода" :
                "Цвет показывает нагрузку. Серый — нет данных. Разрывы считаются отдельно по шести направлениям.";
        }

        internal void PauseInspection()
        {
            linkCanvas.gameObject.SetActive(false);
            surveySummary.text = "Редактирование сборки";
            surveyDetail.text = "Карта обновится после установки.";
        }

        internal void ShowSurvey(VehicleStrength.Survey survey, HashSet<int> selected, IEnumerable<int> faded)
        {
            report = survey;
            modelLabel.text = $"«{StudReleaseNames[(int)survey.Mode]}»   ·   ±X, ±Y, ±Z";
            var hidden = new HashSet<int>(faded);
            linkCanvas.gameObject.SetActive(game.LinkView);
            points.Clear();
            inspected.Clear();
            foreach (var p in game.Assembly.Parts) inspected.Add(p.Id, p);
            bool all = selected.Count == 0;
            var occupied = new HashSet<(int, int)>();
            int count = 0, released = 0, available = 0;
            float peak = 0;
            for (int i = 0; i < game.Assembly.Connections.Count; i++)
            {
                var link = game.Assembly.Connections[i];
                occupied.Add((link.PartA, link.MountA));
                occupied.Add((link.PartB, link.MountB));
                if (!all && !selected.Contains(link.PartA) && !selected.Contains(link.PartB)) continue;
                count++;
                float ratio = survey.Peak[i];
                if (survey.Released[i]) released++;
                peak = Mathf.Max(peak, ratio);
                if (!game.LinkView || hidden.Contains(link.PartA) || hidden.Contains(link.PartB)) continue;
                bool second = selected.Contains(link.PartB) && !selected.Contains(link.PartA);
                Add(second ? link.PartB : link.PartA, second ? link.MountB : link.MountA, i);
            }
            if (game.LinkView && showFree)
                foreach (var part in game.Assembly.Parts)
                {
                    if ((!all && !selected.Contains(part.Id)) || hidden.Contains(part.Id)) continue;
                    for (int j = 0; j < part.Spec.Mounts.Count; j++)
                        if (!part.Spec.Mounts[j].Legacy && !occupied.Contains((part.Id,j)))
                        {
                            Add(part.Id, j, -1);
                            available++;
                        }
                }
            string scope = all ? "Сборка" : "Выделение";
            surveySummary.text = $"{scope}   ·   креплений {count}\n" +
                (count == 0 ? "Нет нагрузки на крепления" : $"Пик {peak:P0}    ·    разрывов {released}");
            overview = inspected.TryGetValue(survey.Anchor, out var anchor)
                ? $"Опора   {ShortName(anchor)}  №{anchor.Id}\nСвязей без обхода во всей сборке   {survey.Bridges}" : "Добавьте детали в мастерскую.";
            if (game.LinkView) overview += showFree ? $"\nСвободных точек   {available}" : "\nНаведите курсор на точку";
            // Draw overloaded connections over less stressed ones in the overview.
            if (game.LinkView)
                points.Sort((a, b) => (a.Edge < 0 ? -1f : survey.Peak[a.Edge])
                    .CompareTo(b.Edge < 0 ? -1f : survey.Peak[b.Edge]));
            surveyDetail.text = overview;
            hoverMark = -1;
            projectDirty = true;

            void Add(int id, int mountIndex, int edge)
            {
                Mount m = inspected[id].WorldMount(mountIndex);
                points.Add((m.Position, m.Normal, edge, id, mountIndex));
            }
        }

        static string ShortName(VehiclePart p) => p.Spec.Name.Length <= 19 ? p.Spec.Name : p.Spec.Name.Substring(0, 18) + "…";

        internal void ProjectLinks(Camera camera)
        {
            if (!linkCanvas.gameObject.activeInHierarchy) return;
            Matrix4x4 matrix = camera.projectionMatrix * camera.worldToCameraMatrix;
            Vector2 size = root.rect.size;
            bool update = projectDirty || lastProjectionMatrix != matrix || lastCanvas != size;
            if (update)
            {
                projectDirty = false;
                lastProjectionMatrix = matrix;
                lastCanvas = size;
                foreach (var batch in batches) batch.Marks.Clear();
                int shown = 0;
                for (int i = 0; i < points.Count; i++)
                {
                    var item = points[i];
                    Vector3 pixel = camera.WorldToScreenPoint(item.Point);
                    if (pixel.z < camera.nearClipPlane || !camera.pixelRect.Contains(pixel)) continue;
                    Vector2 dir = camera.WorldToScreenPoint(item.Point + item.Normal * .05f) - pixel;
                    int index = shown++ / WorkshopConnections.Batch;
                    if (index == batches.Count)
                    {
                        var rect = MakeRect(linkCanvas, "Mounts", TopLeft, 0, 0, 0, 0);
                        rect.anchorMin = BottomLeft;
                        rect.anchorMax = TopRight;
                        var graphic = rect.gameObject.AddComponent<WorkshopConnections>();
                        graphic.raycastTarget = false;
                        batches.Add(graphic);
                    }
                    int edge = item.Edge;
                    Color tint = edge < 0 ? new Color(.18f,.66f,1) :
                        BrickShiftGame.LoadColor(report.Peak[edge]);
                    batches[index].Marks.Add(new WorkshopConnections.Mark((Vector2)pixel / canvas.scaleFactor - Vector2.up * size.y,
                        dir.magnitude < .5f ? Vector2.zero : dir.normalized, tint, edge >= 0 && report.Branch[edge] > 0, edge < 0, i));
                }
                foreach (var batch in batches)
                {
                    batch.Detailed = game.SelectionCount > 0 && points.Count <= 64;
                    batch.Hover = hoverMark;
                    batch.SetVerticesDirty();
                }
            }
            if (Mouse.current == null) return;
            Vector2 pointer = Mouse.current.position.ReadValue();
            if (!update && pointer == lastPointer) return;
            lastPointer = pointer;
            Vector2 local = CanvasPoint(pointer);
            int best = -1;
            float distance = 100;
            if (!Covers(pointer))
                foreach (var batch in batches)
                foreach (var mark in batch.Marks)
                {
                    float d = (mark.Point - local).sqrMagnitude;
                    if (d > distance) continue;
                    best = mark.Index;
                    distance = d;
                }
            if (best == hoverMark) return;
            hoverMark = best;
            foreach (var batch in batches)
            {
                batch.Hover = best;
                batch.SetVerticesDirty();
            }
            surveyDetail.text = best < 0 ? overview : DescribePoint(best);
        }

        string DescribePoint(int index)
        {
            var mark = points[index];
            var part = inspected[mark.Part];
            var mount = part.WorldMount(mark.Mount);
            string type = mount.Kind switch
            {
                MountKind.Stud => "Шип", MountKind.Socket => "Гнездо", MountKind.AxlePin => "Ось",
                MountKind.WheelHub => "Ступица", MountKind.Seat or MountKind.Passenger => "Сиденье",
                _ => mount.HasPivot ? "Шарнир" : "Защёлка"
            };
            if (mark.Edge < 0) return $"{ShortName(part)}  №{part.Id}\n{type}   ·   свободно";
            var link = game.Assembly.Connections[mark.Edge];
            int branch = report.Branch[mark.Edge];
            string state = report.Released[mark.Edge] ? "  ·  разрыв" :
                report.Gap[mark.Edge] > 0 ? $"  ·  зазор {report.Gap[mark.Edge]:P0}" : "";
            return $"Детали №{link.PartA} и №{link.PartB}\n{type}   ·   пик {report.Peak[mark.Edge]:P0}{state}\n" +
                (branch > 0 ? $"Без всей связи отделится деталей: {branch}" : "Есть обходная связь");
        }
    }
}
