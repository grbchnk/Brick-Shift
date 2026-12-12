using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        internal bool Engineering { get; private set; }
        internal bool LinkView { get; private set; }
        internal int TestGravity { get; private set; } = 5;
        readonly List<FadedPart> inspectionMaterials = new();
        VehicleStrength.Survey survey;
        float surveySize;
        bool inspectionDirty, inspectionPaused;
        static readonly Color[] Grades =
        {
            new(.11f,.72f,.41f), new(.97f,.78f,.1f), new(1,.44f,.08f), new(.93f,.16f,.19f), new(.56f,.59f,.64f)
        };

        internal static Color LoadColor(float ratio)
        {
            if (ratio < 0 || !float.IsFinite(ratio)) return Grades[4];
            // Bound the shared material cache to the same 256 samples as the legend.
            float t = Mathf.Round(Mathf.Clamp01(ratio) * 255) / 255;
            if (t <= .4f) return Color.Lerp(Grades[0], Grades[1], t / .4f);
            if (t <= .72f) return Color.Lerp(Grades[1], Grades[2], (t - .4f) / .32f);
            return Color.Lerp(Grades[2], Grades[3], (t - .72f) / .28f);
        }

        internal void ToggleEngineering()
        {
            Engineering = !Engineering;
            ClearInspectionMaterials();
            hud.RefreshEngineering();
        }

        internal void SetInspection(bool links, int gravity)
        {
            LinkView = links;
            TestGravity = gravity;
            ClearInspectionMaterials();
            hud.RefreshEngineering();
        }

        void ClearInspectionMaterials()
        {
            inspectionDirty = Engineering;
            if (inspectionMaterials.Count == 0) return;
            foreach (var original in inspectionMaterials) original.Restore();
            inspectionMaterials.Clear();
            foreach (var item in tintedParts)
                if (item != null) WorkshopArt.Highlight(item, true);
        }

        void UpdateEngineering()
        {
            if (!Engineering) return;
            if (surveySize != GamePreferences.Current.ModelSize || (survey != null &&
                (survey.Mode != GamePreferences.Current.StudRelease || survey.Gravity != TestGravity)))
            {
                surveySize = GamePreferences.Current.ModelSize;
                survey = null;
                ClearInspectionMaterials();
            }
            bool paused = held != null || jointDrag != null;
            if (inspectionPaused != paused)
            {
                inspectionPaused = paused;
                ClearInspectionMaterials();
            }
            if (inspectionDirty)
            {
                inspectionDirty = false;
                if (paused)
                {
                    hud.PauseInspection();
                    return;
                }
                survey ??= VehicleStrength.Inspect(assembly, TestGravity);
                var selected = new HashSet<int>(selectionIds);
                foreach (var part in assembly.Parts)
                {
                    if (fadedParts.ContainsKey(part.Id)) continue;
                    bool focus = selected.Contains(part.Id);
                    Color tint = LoadColor(survey.Worst.TryGetValue(part.Id, out float value) ? value : -1);
                    Material material = LinkView ? (focus ? art.InspectionMaterial(new Color(.98f,.7f,.17f,.27f)) :
                        art.HiddenMaterial) : art.InspectionMaterial(tint);
                    Transform item = partViews[part.Id];
                    inspectionMaterials.Add(new FadedPart(item, material, pickable:true));
                    if (focus) WorkshopArt.Highlight(item, false);
                }
                hud.ShowSurvey(survey, selected, fadedParts.Keys);
            }
            if (LinkView) hud.ProjectLinks(view);
        }
    }
}
