// Run with Invoke-VehiclePhysicsAudit.ps1 -AuditScript VehicleCatalogAudit.cs in Play Mode.
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
var game = UnityEngine.Object.FindFirstObjectByType<BrickShift.BrickShiftGame>();
var hud = game.GetType().GetField("hud", flags).GetValue(game);
var catalog = BrickShift.PartSpec.Catalog;
var results = new System.Collections.Generic.List<object>();
var assembly = new BrickShift.VehicleAssembly();
foreach (var field in new[] {"selectedSpecs", "hoverSpecs"})
{
    var type = hud.GetType().GetField(field, flags).FieldType;
    var panel = (UnityEngine.RectTransform)new UnityEngine.GameObject("Specs audit", typeof(UnityEngine.RectTransform)).transform;
    panel.gameObject.SetActive(false);
    var stats = System.Activator.CreateInstance(type, flags, null, new object[] {hud, panel, field == "hoverSpecs"}, null);
    var root = (UnityEngine.RectTransform)type.GetField("root", flags).GetValue(stats);
    try
    {
        for (int i = 0; i < catalog.Length; i++)
        {
            var part = catalog[i];
            if (part.Shape != BrickShift.PartShape.Axle && part.Shape != BrickShift.PartShape.Tire) continue;
            var kind = (BrickShift.PartKind)i;
            var fresh = assembly.NewPart(kind);
            type.GetMethod("Show", flags).Invoke(stats, new object[] {kind, ""});
            var labels = root.GetComponentsInChildren<UnityEngine.UI.Text>(true);
            var missing = new System.Collections.Generic.List<string>();
            foreach (var label in labels)
            {
                if (!label.transform.parent.gameObject.activeSelf || label.resizeTextForBestFit) continue;
                if (label.preferredHeight > label.rectTransform.sizeDelta.y + 2)
                    missing.Add(label.text);
            }
            var detail = ((UnityEngine.UI.Text)type.GetField("detailText", flags).GetValue(stats)).text;
            var tire = part.TireTuning;
            float stiffness = (float)typeof(BrickShift.TireProfile).GetField("StiffnessNPerMm", flags).GetValue(tire);
            bool valid = part.Shape != BrickShift.PartShape.Tire || (tire.Material == BrickShift.WheelMaterial.Rubber ? stiffness > 0 : stiffness == 0);
            results.Add(new { field, id = i, kind = kind.ToString(), name = part.Name, detail,
                drive = part.AxleTuning.Class.ToString(), stiffness, missing,
                pass = valid && fresh.Kind == kind && missing.Count == 0 });
        }
    }
    finally { UnityEngine.Object.DestroyImmediate(panel.gameObject); }
}
return results;
