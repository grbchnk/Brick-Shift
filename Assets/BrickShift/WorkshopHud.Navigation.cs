using UnityEngine;
using UnityEngine.UI;

namespace BrickShift
{
    sealed partial class WorkshopHud
    {
        RectTransform navigationPanel;
        Button projection;
        readonly RectTransform[] compass = new RectTransform[3];
        readonly Text[] axisLetters = new Text[3];
        static readonly Color[] axisColors = { new(.83f,.18f,.18f), new(.08f,.57f,.24f), new(.13f,.39f,.9f) };
        Quaternion lastOrientation;
        bool? lastProjection;

        RectTransform arrowLayer, contactLayer;
        readonly RectTransform[] arrows = new RectTransform[3];

        internal void ShowArrows(bool show) => arrowLayer.gameObject.SetActive(show);

        internal void PositionArrow(int index, Vector2 center, Vector2 direction, bool visible)
        {
            var arrow = arrows[index];
            arrow.gameObject.SetActive(visible);
            if (!visible) return;
            arrow.anchoredPosition = CanvasPoint(center) + direction * 24;
            arrow.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
        }

        internal int ArrowAt(Vector2 point)
        {
            for (int i = 0; i < arrows.Length; i++)
                if (Contains(arrows[i], point)) return i;
            return -1;
        }

        internal void DrawContacts(Camera camera, System.Collections.Generic.List<Vector3> points)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (i == contactLayer.childCount)
                {
                    var dot = Block(contactLayer, "Mount", TopLeft, 0, 0, 10, 10, WorkshopPalette.Ink);
                    dot.GetComponent<Image>().raycastTarget = false;
                    Block(dot, "Contact", TopLeft, 1.5f, -1.5f, 7, 7, WorkshopPalette.Mint).GetComponent<Image>().raycastTarget = false;
                }
                var item = (RectTransform)contactLayer.GetChild(i);
                Vector3 screen = camera.WorldToScreenPoint(points[i]);
                item.gameObject.SetActive(screen.z > camera.nearClipPlane);
                item.anchoredPosition = CanvasPoint(screen) + new Vector2(-5, 5);
            }
            for (int i = points.Count; i < contactLayer.childCount; i++)
                contactLayer.GetChild(i).gameObject.SetActive(false);
        }

        void CreateNavigation()
        {
            contactLayer = MakeRect(root, "Mount preview", TopLeft, 0, 0, 0, 0);
            arrowLayer = MakeRect(root, "Movement handles", TopLeft, 0, 0, 0, 0);
            contactLayer.SetAsFirstSibling();
            arrowLayer.SetAsFirstSibling();
            for (int i = 0; i < 3; i++)
            {
                var arrow = arrows[i] = MakeRect(arrowLayer, "Move " + "XYZ"[i], TopLeft, 0, 0, 75, 20);
                arrow.pivot = new Vector2(0, .5f);
                Block(arrow, "Stem", TopLeft, 0, -8, 73, 4, axisColors[i], true).GetComponent<Image>().raycastTarget = false;
                for (int side = -1; side <= 1; side += 2)
                {
                    var head = Block(arrow, "Tip", TopLeft, 61, -8, 15, 4, axisColors[i], true);
                    head.GetComponent<Image>().raycastTarget = false;
                    head.pivot = new Vector2(1, .5f);
                    head.anchoredPosition = new Vector2(74, -10);
                    head.localRotation = Quaternion.Euler(0, 0, side * 32);
                }
            }
            arrowLayer.gameObject.SetActive(false);
            navigationPanel = Block(root, "View controls", TopRight, -136, -HeaderHeight - 48, 120, 236, WorkshopPalette.Panel);
            for (int i = 0; i < 3; i++)
            {
                compass[i] = Block(navigationPanel, "Axis", TopLeft, 60, -49, 30, 2, axisColors[i], true);
                compass[i].pivot = new Vector2(0, .5f);
                axisLetters[i] = Label(navigationPanel, "XYZ"[i].ToString(), TopLeft, 0, 0, 19, 19, 15,
                    axisColors[i], TextAnchor.MiddleCenter, true);
            }
            Side(0, "−X", "Слева", 90, 0);
            Side(1, "+X", "Справа", -90, 0);
            Side(2, "+Y", "Сверху", 0, 90);
            Side(3, "−Y", "Снизу", 0, -90);
            Side(4, "+Z", "Спереди", 180, 0);
            Side(5, "−Z", "Сзади", 0, 0);
            projection = Action(navigationPanel, "Перспектива", TopLeft, 6, -185, 108, 24, game.SwitchProjection, 13);
            BindHover(projection.gameObject, "Переключить проекцию  Num 5");
            var fit = Action(navigationPanel, "В кадр   F", TopLeft, 6, -211, 108, 22, game.FitCamera, 13);
            BindHover(fit.gameObject, "Показать выделение или всю сборку");

            void Side(int index, string label, string hint, float yaw, float pitch)
            {
                var button = Action(navigationPanel, label, TopLeft, 6 + index % 2 * 56, -94 - index / 2 * 30,
                    52, 27, () => game.OrientView(yaw, pitch), 15);
                button.GetComponentInChildren<Text>().color = axisColors[index / 2];
                BindHover(button.gameObject, hint);
            }
        }

        internal void UpdateOrientation(Quaternion rotation, bool parallel)
        {
            if (lastProjection != parallel)
            {
                projection.GetComponentInChildren<Text>().text = parallel ? "Орто" : "Перспектива";
                lastProjection = parallel;
            }
            if (lastOrientation == rotation) return;
            lastOrientation = rotation;
            for (int i = 0; i < 3; i++)
            {
                Vector2 v = Quaternion.Inverse(rotation) * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward);
                compass[i].sizeDelta = new Vector2(v.magnitude * 30, 2);
                compass[i].localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg);
                axisLetters[i].rectTransform.anchoredPosition = new Vector2(50.5f, -39.5f) + v * 38;
            }
        }
    }
}
