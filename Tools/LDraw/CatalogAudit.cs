// Evaluate through the Unity Pipeline editor. Tests the generated catalogue with production placement and physics.

const System.Reflection.BindingFlags Members = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
System.Reflection.Assembly runtime = typeof(BrickShift.TestVehicle).Assembly;
System.Type artType = runtime.GetType("BrickShift.WorkshopArt");
var art = System.Activator.CreateInstance(artType, new object[] {
    UnityEngine.Shader.Find("Universal Render Pipeline/Lit"), UnityEngine.Shader.Find("Universal Render Pipeline/Unlit")
});
System.Reflection.MethodInfo makePart = artType.GetMethod("Part", Members);
var rows = new System.Collections.Generic.List<object>();
var bad = new System.Collections.Generic.List<string>();
var catalog = BrickShift.PartSpec.Catalog;

BrickShift.PartKind Find(string id) => BrickShift.PartSpec.TryFindLDraw(id, out BrickShift.PartKind kind) ? kind :
    throw new System.InvalidOperationException("Missing LDraw ID " + id);

if (Find("3001.DAT") != BrickShift.PartKind.Brick24 || Find("3068a") != BrickShift.PartKind.Tile22)
    throw new System.InvalidOperationException("Existing catalogue ID aliases failed.");
if (Find("3035") != BrickShift.PartKind.Chassis || Find("3023b") != BrickShift.PartKind.Plate12 || Find("3023") != BrickShift.PartKind.Plate12 ||
    Find("6141") != BrickShift.PartKind.RoundPlate11 || Find("4073") != BrickShift.PartKind.RoundPlate11)
    throw new System.InvalidOperationException("Redirected official part IDs no longer resolve to their stock cards.");

var anchorKinds = new System.Collections.Generic.List<BrickShift.PartKind> {
    BrickShift.PartKind.Brick24, BrickShift.PartKind.Plate24, BrickShift.PartKind.Brick, BrickShift.PartKind.Plate11,
    BrickShift.PartKind.SingleHolder12, BrickShift.PartKind.TwinHolder22, BrickShift.PartKind.Axle
};
for (int i = System.Enum.GetValues(typeof(BrickShift.PartKind)).Length; i < catalog.Length; i++)
    anchorKinds.Add((BrickShift.PartKind)i);

BrickShift.VehicleAssembly Mate(BrickShift.PartKind kind, BrickShift.PartKind anchorKind)
{
    var recipe = new BrickShift.VehicleAssembly();
    BrickShift.VehiclePart anchor = recipe.NewPart(anchorKind);
    if (!recipe.Place(anchor)) return null;
    BrickShift.VehiclePart held = recipe.NewPart(kind);
    for (int i = 0; i < anchor.Spec.Mounts.Count; i++)
    {
        BrickShift.Mount destination = anchor.WorldMount(i);
        if (!held.Spec.Mounts.Any(m => m.Accepts(destination))) continue;
        for (int turn = 0; turn < 4; turn++)
        foreach (bool flipped in new[] {false, true})
        foreach (BrickShift.VehiclePart option in recipe.SnapsAt(held, turn, anchor.Id, i, destination, flipped))
            if (recipe.Place(option))
                return recipe;
    }
    return null;
}

for (int i = System.Enum.GetValues(typeof(BrickShift.PartKind)).Length; i < catalog.Length; i++)
{
    BrickShift.PartKind kind = (BrickShift.PartKind)i;
    BrickShift.PartSpec spec = catalog[i];
    BrickShift.VehicleAssembly recipe = null;
    foreach (BrickShift.PartKind anchor in anchorKinds)
    {
        if (anchor == kind) continue;
        recipe = Mate(kind, anchor);
        if (recipe != null) break;
    }
    if (recipe == null)
    {
        bad.Add($"{spec.LDrawId}: cannot snap to a peer");
        continue;
    }
    if (spec.Category == BrickShift.PartCategory.WheelMounts)
    {
        BrickShift.VehicleAssembly axle = Mate(Find("4624"), kind);
        if (axle == null || axle.AxleFor(axle.Parts[1].Id)?.Kind != kind)
            bad.Add($"{spec.LDrawId}: cannot accept the standard wheel");
    }
    BrickShift.VehiclePart part = recipe.Parts[1];
    if (UnityEngine.JsonUtility.FromJson<BrickShift.VehiclePart>(UnityEngine.JsonUtility.ToJson(part)).Kind != kind)
        bad.Add($"{spec.LDrawId}: JSON did not restore part ID");
    if (spec.Mass <= 0 || spec.Volumes.Count == 0 || spec.Volumes.Count > 24 ||
        spec.DimensionsMm.x <= 0 || spec.DimensionsMm.y <= 0 || spec.DimensionsMm.z <= 0)
        bad.Add($"{spec.LDrawId}: invalid mass, dimensions or colliders");

    UnityEngine.Transform view = (UnityEngine.Transform)makePart.Invoke(art, new object[] { null, part, true, false, false });
    UnityEngine.MeshFilter geometry = view.GetComponentInChildren<UnityEngine.MeshFilter>();
    var collider = view.GetComponentsInChildren<UnityEngine.Collider>();
    var renderer = view.GetComponentInChildren<UnityEngine.Renderer>();
    bool glass = spec.Category == BrickShift.PartCategory.Glazing;
    bool transparent = renderer.sharedMaterials.Any(m => m.renderQueue == (int)UnityEngine.Rendering.RenderQueue.Transparent && m.color.a < 1);
    if (geometry == null || geometry.sharedMesh.vertexCount == 0 || collider.Length == 0 ||
        glass && !transparent || part.IsWheel && !collider.OfType<UnityEngine.MeshCollider>().Any(m => m.convex))
        bad.Add($"{spec.LDrawId}: missing geometry, collision or expected transparency");
    System.Type strength = runtime.GetType("BrickShift.VehicleStrength");
    var index = recipe.Parts.Select((p, ix) => (p.Id, ix)).ToDictionary(x => x.Id, x => x.ix);
    var model = System.Activator.CreateInstance(strength, recipe, index);
    int links = ((System.Array)strength.GetField("Fasteners", Members).GetValue(model)).Length;
    if (links == 0) bad.Add($"{spec.LDrawId}: no breakable links");
    rows.Add(new { id = spec.LDrawId, peer = recipe.Parts[0].Spec.LDrawId, links, boxes = collider.Length, transparent });
    if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(view.gameObject);
    else UnityEngine.Object.DestroyImmediate(view.gameObject);
}

bool glassFits = Mate(Find("60601"), Find("60592")) != null;
if (!glassFits) bad.Add("60601: glass does not fit the matching 60592 window frame");

object physics = null;
if (UnityEngine.Application.isPlaying)
{
    BrickShift.VehicleAssembly recipe = Mate(Find("4624"), BrickShift.PartKind.SingleHolder12);
    if (recipe == null) throw new System.InvalidOperationException("The selected pilot wheel cannot fit the stock holder");
    var origin = new UnityEngine.GameObject("LDraw catalogue audit");
    var scene = UnityEngine.SceneManagement.SceneManager.CreateScene("LDraw audit", new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(origin, scene);
    BrickShift.TestVehicle runner = origin.AddComponent<BrickShift.TestVehicle>();
    typeof(BrickShift.TestVehicle).GetMethod("Assemble", Members).Invoke(runner,
        new object[] { recipe, art, false, false, null, UnityEngine.Quaternion.identity, null });
    typeof(BrickShift.TestVehicle).GetProperty("SimulatedSeparately", Members).SetValue(runner, true);
    for (int i = 0; i < 8; i++) UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(scene).Simulate(.005f);
    bool wheelJoint = origin.GetComponentsInChildren<UnityEngine.HingeJoint>().Length == 1;
    var wheel = recipe.Parts.First(p => p.IsWheel);
    typeof(BrickShift.TestVehicle).GetMethod("Strike", Members).Invoke(runner,
        new object[] { wheel.Id, UnityEngine.Vector3.up * wheel.Spec.Radius, UnityEngine.Vector3.up, 100000f });
    var broken = (System.Collections.ICollection)typeof(BrickShift.TestVehicle).GetProperty("BrokenMounts", Members).GetValue(runner);
    if (!wheelJoint || broken.Count == 0)
        bad.Add("4624: wheel hinge or detachment failed");
    var thumbRoot = new UnityEngine.GameObject("LDraw preview audit");
    System.Type thumbsType = runtime.GetType("BrickShift.PartThumbs");
    var thumbs = System.Activator.CreateInstance(thumbsType, thumbRoot.transform, art);
    thumbsType.GetMethod("Icon", Members).Invoke(thumbs, new object[] { Find("3823") });
    var buffer = (UnityEngine.RenderTexture)thumbsType.GetField("buffer", Members).GetValue(thumbs);
    var previous = UnityEngine.RenderTexture.active;
    UnityEngine.RenderTexture.active = buffer;
    var rgba = new UnityEngine.Texture2D(buffer.width, buffer.height, UnityEngine.TextureFormat.RGBA32, false);
    rgba.ReadPixels(new UnityEngine.Rect(0, 0, buffer.width, buffer.height), 0, 0);
    UnityEngine.RenderTexture.active = previous;
    var pixels = rgba.GetPixels32();
    int translucentPixels = pixels.Count(p => p.a > 0 && p.a < 255);
    int emptyPixels = pixels.Count(p => p.a == 0);
    if (translucentPixels == 0 || emptyPixels == 0)
        bad.Add("3823: miniature has no transparent background or translucent glass pixels");
    physics = new { wheelJoint, broken = broken.Count, mass = runner.Body.mass, translucentPixels, emptyPixels };
    thumbsType.GetMethod("Dispose", Members).Invoke(thumbs, null);
    UnityEngine.Object.Destroy(rgba);
    UnityEngine.Object.Destroy(thumbRoot);
    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
}

int originalStockCount = (int)BrickShift.PartKind.FigureStanding;
string[] updated = catalog.Take(originalStockCount).Where(p => p.UsesLDrawGeometry).Select(p => p.LDrawId ?? p.Name).ToArray();
var starter = BrickShift.VehicleAssembly.Starter();
if (starter.Parts.Count == 0 || !starter.Parts.Any(p => p.IsWheel) || starter.Connections.Count == 0)
    bad.Add("The stock starter build no longer assembles");
foreach (int index in Enumerable.Range(0, originalStockCount))
{
    if (!catalog[index].UsesLDrawGeometry)
    {
        bad.Add($"{(BrickShift.PartKind)index}: stock model still uses procedural geometry");
        continue;
    }
    var oldPart = new BrickShift.VehiclePart(0, (BrickShift.PartKind)index, UnityEngine.Vector3.zero,
        UnityEngine.Quaternion.identity, BrickShift.WheelRole.Free);
    var view = (UnityEngine.Transform)makePart.Invoke(art, new object[] { null, oldPart, true, false, false });
    if (view.childCount == 0 || view.GetComponentInChildren<UnityEngine.MeshFilter>().sharedMesh.name != $"{oldPart.Spec.GeometryLDrawId}.dat" ||
        view.GetComponentsInChildren<UnityEngine.Collider>().Length == 0)
        bad.Add($"{oldPart.Spec.LDrawId}: updated stock geometry did not reach the physics view");
    if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(view.gameObject);
    else UnityEngine.Object.DestroyImmediate(view.gameObject);
}
if (UnityEngine.Application.isPlaying) artType.GetMethod("Dispose", Members).Invoke(art, null);
return new { count = rows.Count, updated, glassFits, physics, errors = bad, parts = rows };
