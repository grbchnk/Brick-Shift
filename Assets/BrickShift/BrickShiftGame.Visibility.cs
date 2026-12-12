using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        // View filters never remove parts from the connection graph. Only the
        // workshop picking layer changes, so joint sweeps still see hidden solids.
        sealed class FadedPart
        {
            readonly List<(Renderer Renderer, Material[] Slots, ShadowCastingMode Shadows)> surfaces = new();
            readonly List<(GameObject Object, int Layer)> layers = new();

            internal FadedPart(Transform root, Material neutral, bool pickable = false)
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
                {
                    Material[] slots = renderer.sharedMaterials;
                    surfaces.Add((renderer, slots, renderer.shadowCastingMode));
                    var faded = new Material[slots.Length];
                    System.Array.Fill(faded, neutral);
                    renderer.sharedMaterials = faded;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                if (pickable) return;
                int ignorePicking = LayerMask.NameToLayer("Ignore Raycast");
                foreach (Collider shape in root.GetComponentsInChildren<Collider>())
                {
                    GameObject obj = shape.gameObject;
                    if (obj.layer == ignorePicking) continue;
                    layers.Add((obj, obj.layer));
                    obj.layer = ignorePicking;
                }
            }

            internal void Restore()
            {
                foreach (var surface in surfaces)
                {
                    surface.Renderer.sharedMaterials = surface.Slots;
                    surface.Renderer.shadowCastingMode = surface.Shadows;
                }
                foreach (var layer in layers) layer.Object.layer = layer.Layer;
            }
        }

        readonly Dictionary<int, FadedPart> fadedParts = new();
        readonly HashSet<int> hiddenParts = new();
        HashSet<int> isolatedParts;
        float sliceMin, sliceMax, sliceHeight;
        bool sliceActive;
        internal bool SliceFromBelow { get; private set; }
        internal bool SmoothSlice { get; private set; }
        internal bool Isolating => isolatedParts != null;
        internal int HiddenCount => fadedParts.Count;
        internal int SliceSteps => Mathf.Max(1, Mathf.CeilToInt((sliceMax - sliceMin) / PartSpec.Plate - .0001f));
        internal float SliceValue => sliceActive ? (sliceHeight - sliceMin) / PartSpec.Plate :
            SliceFromBelow ? 0 : SliceSteps;
        internal bool HasVisibilityFilter => Isolating || hiddenParts.Count > 0 || sliceActive;

        internal void HideSelection()
        {
            if (held != null || selectionIds.Count == 0) return;
            hiddenParts.UnionWith(selectionIds);
            RefreshVisibility();
        }

        internal void ToggleIsolation()
        {
            if (Isolating) isolatedParts = null;
            else if (held == null && selectionIds.Count > 0) isolatedParts = new HashSet<int>(selectionIds);
            else return;
            RefreshVisibility();
        }

        void ResetVisibility()
        {
            hiddenParts.Clear();
            isolatedParts = null;
            sliceActive = false;
        }

        internal void ShowAllParts()
        {
            ResetVisibility();
            RefreshVisibility();
        }

        internal void SetSlice(float value)
        {
            value = Mathf.Clamp(SmoothSlice ? value : Mathf.Round(value), 0, SliceSteps);
            sliceActive = SliceFromBelow ? value > .0001f : value < SliceSteps - .0001f;
            sliceHeight = sliceMin + value * PartSpec.Plate;
            RefreshVisibility();
        }

        internal void ToggleSliceDirection()
        {
            SliceFromBelow = !SliceFromBelow;
            if (sliceActive) SetSlice(SliceValue);
            else hud.RefreshVisibilityControls();
        }

        internal void ToggleSliceStep()
        {
            SmoothSlice = !SmoothSlice;
            SetSlice(SliceValue);
        }

        void UpdateSliceRange()
        {
            Bounds bounds = default;
            for (int i = 0; i < assembly.Parts.Count; i++)
            {
                Bounds b = assembly.Parts[i].WorkshopBounds;
                if (i == 0) bounds = b;
                else bounds.Encapsulate(b);
            }
            if (beforePickup != null) bounds.Encapsulate(pickedBounds);
            sliceMin = bounds.min.y;
            sliceMax = bounds.max.y;
            if (sliceActive)
            {
                float value = Mathf.Clamp(SliceValue, 0, SliceSteps);
                if (!SmoothSlice) value = Mathf.Round(value);
                sliceHeight = sliceMin + value * PartSpec.Plate;
                sliceActive = SliceFromBelow ? value > 0 : value < SliceSteps;
            }
        }

        bool OutsideSlice(VehiclePart part)
        {
            if (!sliceActive) return false;
            Bounds bounds = part.WorkshopBounds;
            return SliceFromBelow ? bounds.min.y < sliceHeight - .001f : bounds.max.y > sliceHeight + .001f;
        }

        void ApplyVisibility()
        {
            ClearInspectionMaterials();
            if (!HasVisibilityFilter && fadedParts.Count == 0) return;
            bool Filtered(VehiclePart p) => hiddenParts.Contains(p.Id) ||
                (Isolating && !isolatedParts.Contains(p.Id)) || OutsideSlice(p);
            // A slice must never turn a group into an editable fragment.
            var obscured = new HashSet<string>();
            foreach (var part in assembly.Parts)
                if (part.GroupId != null && Filtered(part)) obscured.Add(part.GroupId);
            foreach (VehiclePart part in assembly.Parts)
            {
                int id = part.Id;
                bool hide = part.GroupId != null ? obscured.Contains(part.GroupId) : Filtered(part);
                if (hide)
                {
                    if (!fadedParts.ContainsKey(id)) fadedParts.Add(id, new FadedPart(partViews[id], art.HiddenMaterial));
                }
                else if (fadedParts.Remove(id, out FadedPart faded)) faded.Restore();
            }
            selectionIds.RemoveAll(fadedParts.ContainsKey);
        }

        void RefreshVisibility()
        {
            hud.ClosePaintPalette();
            int previous = selectionIds.Count;
            ApplyVisibility();
            InvalidateSnap();
            if (previous != selectionIds.Count)
            {
                UpdateSelection();
                hud.Refresh();
            }
            else hud.RefreshVisibilityControls();
            hud.HoverWorkshopPart(null, default);
        }

        enum BoxMode { Replace, Add, Subtract }
        BoxMode boxMode, initialBoxMode;
        bool drawingBox;
        readonly Vector2[] corners = new Vector2[8];

        void SelectVisible()
        {
            if (held != null) return;
            selectionIds.Clear();
            foreach (var part in assembly.Parts)
                if (!fadedParts.ContainsKey(part.Id)) selectionIds.Add(part.Id);
            FinishSelection();
        }

        void FinishSelection()
        {
            hud.ClosePaintPalette();
            if (selectionIds.Count > 0) BrickAudio.Editor(BrickAudio.Cue.Select);
            UpdateSelection();
            hud.Refresh();
        }

        bool HandleSelectionBox(Mouse mouse, Keyboard keys)
        {
            if (!drawingBox && (!pendingWorkshopClick || pressedPartId != 0 || held != null)) return false;
            if (mouse == null || (!mouse.leftButton.isPressed && !mouse.leftButton.wasReleasedThisFrame) ||
                keys?.escapeKey.wasPressedThisFrame == true || mouse.rightButton.wasPressedThisFrame)
            {
                CancelSelectionBox();
                hud.Refresh();
                return true;
            }
            Vector2 point = mouse.position.ReadValue();
            if (!drawingBox)
            {
                float threshold = Mathf.Clamp(Screen.height * .0075f, 5, 12);
                if ((point - workshopPressPoint).sqrMagnitude < threshold * threshold)
                {
                    if (mouse.leftButton.wasReleasedThisFrame && boxMode != BoxMode.Replace)
                    {
                        pendingWorkshopClick = false;
                        return true;
                    }
                    return false;
                }
                drawingBox = true;
                pendingWorkshopClick = false;
                hud.HoverWorkshopPart(null, default);
            }
            if (keys?.ctrlKey.isPressed == true) boxMode = BoxMode.Subtract;
            else if (keys?.shiftKey.isPressed == true) boxMode = BoxMode.Add;
            else boxMode = initialBoxMode;
            bool crossing = point.x < workshopPressPoint.x;
            Rect area = Rect.MinMaxRect(Mathf.Min(point.x, workshopPressPoint.x), Mathf.Min(point.y, workshopPressPoint.y),
                Mathf.Max(point.x, workshopPressPoint.x), Mathf.Max(point.y, workshopPressPoint.y));
            if (mouse.leftButton.isPressed)
            {
                hud.DrawSelectionBox(area, crossing, boxMode == BoxMode.Subtract);
                return true;
            }

            CancelSelectionBox();
            SelectInside(area, crossing);
            return true;
        }

        void CancelSelectionBox()
        {
            pendingWorkshopClick = drawingBox = false;
            hud.HideSelectionBox();
        }

        void SelectInside(Rect area, bool crossing)
        {
            var ids = boxMode == BoxMode.Replace ? new HashSet<int>() : new HashSet<int>(selectionIds);
            if (boxMode == BoxMode.Replace) selectionIds.Clear();
            var matches = new Dictionary<string, bool>();
            foreach (var p in assembly.Parts)
            {
                if (p.GroupId == null || fadedParts.ContainsKey(p.Id)) continue;
                bool hit = BoxMatches(p.WorkshopBounds, area, crossing);
                if (matches.TryGetValue(p.GroupId, out bool prior)) hit = crossing ? prior || hit : prior && hit;
                matches[p.GroupId] = hit;
            }
            foreach (VehiclePart part in assembly.Parts)
            {
                if (fadedParts.ContainsKey(part.Id) || !(part.GroupId == null
                    ? BoxMatches(part.WorkshopBounds, area, crossing) : matches[part.GroupId])) continue;
                if (boxMode == BoxMode.Subtract) ids.Remove(part.Id);
                else if (ids.Add(part.Id)) selectionIds.Add(part.Id);
            }
            if (boxMode == BoxMode.Subtract) selectionIds.RemoveAll(id => !ids.Contains(id));
            FinishSelection();
        }

        // Test the projected box against both screen axes and the normals of its
        // projected edges. Empty corners of a rotated silhouette must not select it.
        bool BoxMatches(Bounds bounds, Rect area, bool crossing)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector3 world = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 screen = view.WorldToScreenPoint(world);
                if (screen.z < view.nearClipPlane) return false;
                corners[i] = screen;
                if (!crossing && !area.Contains(corners[i])) return false;
            }
            if (!crossing) return true;
            if (Separated(Vector2.right) || Separated(Vector2.up)) return false;
            for (int i = 0; i < 8; i++)
            for (int bit = 1; bit <= 4; bit <<= 1)
                if ((i & bit) == 0 && Separated(Vector2.Perpendicular(corners[i | bit] - corners[i]))) return false;
            return true;

            bool Separated(Vector2 axis)
            {
                float center = Vector2.Dot(axis, area.center);
                float radius = (Mathf.Abs(axis.x) * area.width + Mathf.Abs(axis.y) * area.height) * .5f;
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                foreach (Vector2 corner in corners)
                {
                    float d = Vector2.Dot(axis, corner);
                    min = Mathf.Min(min, d);
                    max = Mathf.Max(max, d);
                }
                return min > center + radius || max < center - radius;
            }
        }
    }
}
