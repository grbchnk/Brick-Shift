// Run in Play Mode with Invoke-VehiclePhysicsAudit.ps1 -AuditScript PhysicsSettingsAudit.cs.
var game = UnityEngine.Object.FindAnyObjectByType<BrickShift.BrickShiftGame>();
if (!UnityEngine.Application.isPlaying || game == null)
    throw new System.InvalidOperationException("Run the BrickShift scene in Play Mode.");

const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic |
    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
var type = game.GetType();
var prefsType = type.Assembly.GetType("BrickShift.GamePreferences");
var prefs = prefsType.GetProperty("Current", Hidden).GetValue(null);
var fromPlaced = typeof(BrickShift.VehicleAssembly).GetMethod("FromPlacedParts", Hidden);
var solverType = type.Assembly.GetType("BrickShift.VehicleStrength");
var fastenerType = solverType.GetNestedType("Fastener", Hidden);
var loadType = solverType.GetNestedType("Load", Hidden);
var output = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Logs", "PhysicsSettingsAudit.txt");
game.StartCoroutine(Run());
return "Running structural and physics settings checks.";

System.Collections.IEnumerator Run()
{
    var lines = new System.Collections.Generic.List<string>();
    var fields = new[] { "ConnectedTrackStructures", "DebrisSleep", "Gravity", "GameSpeed", "ModelSize", "ImpactSlowMotion" };
    var values = new object[] { true, 1, 9.81f, 1f, 1f, false };
    var saved = new object[fields.Length];
    bool background = UnityEngine.Application.runInBackground;
    for (int i = 0; i < fields.Length; i++)
    {
        var field = prefsType.GetField(fields[i]);
        saved[i] = field.GetValue(prefs);
        field.SetValue(prefs, values[i]);
    }

    UnityEngine.Rigidbody shot = null;
    try
    {
        UnityEngine.Application.runInBackground = true;
        game.ReturnToBench();
        var legacy = System.Activator.CreateInstance(prefsType, nonPublic: true);
        var readSaved = prefsType.GetMethod("ReadSavedSettings", Hidden);
        readSaved.Invoke(legacy, new object[] { "{\"Gravity\":9.81}" });
        Check("Existing saves retain standard debris sleep and scripted structures",
            (int)prefsType.GetField("DebrisSleep").GetValue(legacy) == 1 &&
            !(bool)prefsType.GetField("ConnectedTrackStructures").GetValue(legacy));
        readSaved.Invoke(legacy, new object[] { "{\"ConnectedTrackWall\":true}" });
        Check("Previously enabled wall mode migrates to the global setting",
            (bool)prefsType.GetField("ConnectedTrackStructures").GetValue(legacy));
        prefsType.GetField("ConnectedTrackStructures").SetValue(legacy, false);
        var reopened = System.Activator.CreateInstance(prefsType, nonPublic: true);
        readSaved.Invoke(reopened, new object[] { UnityEngine.JsonUtility.ToJson(legacy) });
        Check("A migrated setting stays off when explicitly disabled and saved",
            !(bool)prefsType.GetField("ConnectedTrackStructures").GetValue(reopened));

        var pair = (BrickShift.VehicleAssembly)fromPlaced.Invoke(null, new object[]
        {
            new System.Collections.Generic.List<BrickShift.VehiclePart>
            {
                new(1, BrickShift.PartKind.Brick, UnityEngine.Vector3.zero,
                    UnityEngine.Quaternion.identity, BrickShift.WheelRole.Free),
                new(2, BrickShift.PartKind.Brick, UnityEngine.Vector3.up * BrickShift.PartSpec.Height,
                    UnityEngine.Quaternion.identity, BrickShift.WheelRole.Free)
            }
        });
        Check("Two aligned bricks form one stud connection", pair.Connections.Count == 1);
        Check("A weak pull keeps the stud attached", TestLoads(pair, 1, false) == 0);
        Check("A strong pull separates at the stud", TestLoads(pair, 20, false) == 1);
        Check("A centered push seats the stud", TestLoads(pair, -20, false) == 0);
        Check("Shared acceleration produces no internal separation", TestLoads(pair, 20, true) == 0);

        prefsType.GetField("ConnectedTrackStructures").SetValue(prefs, false);
        game.StartRun();
        var props = (UnityEngine.Transform)type.GetField("looseParts", Hidden).GetValue(game);
        var scriptedCounts = new System.Collections.Generic.Dictionary<int, int>();
        for (int i = 0; i < props.childCount; i++)
        {
            var scripted = props.GetChild(i).GetComponent("TrackBreakable");
            if (scripted != null)
                scriptedCounts.Add(i, (int)scripted.GetType().GetProperty("PieceCount", Hidden).GetValue(scripted));
        }
        Check("Default track builds ten scripted structures and the graph crash wall", scriptedCounts.Count == 10 &&
            props.Find("Crash jump wall").GetComponent<BrickShift.TestVehicle>() != null);
        game.ReturnToBench();
        yield return null;

        prefsType.GetField("ConnectedTrackStructures").SetValue(prefs, true);
        game.StartRun();
        props = (UnityEngine.Transform)type.GetField("looseParts", Hidden).GetValue(game);
        int matched = 0, bricks = 0;
        var solverField = typeof(BrickShift.TestVehicle).GetField("strength", Hidden);
        var partsField = solverType.GetField("Parts");
        foreach (var entry in scriptedCounts)
        {
            var root = props.GetChild(entry.Key);
            int pieces = 0;
            foreach (var section in root.GetComponentsInChildren<BrickShift.TestVehicle>())
                pieces += ((System.Collections.Generic.IReadOnlyList<BrickShift.VehiclePart>)
                    partsField.GetValue(solverField.GetValue(section))).Count;
            if (root.GetComponent("TrackBreakable") == null && pieces == entry.Value) matched++;
            bricks += pieces;
        }
        Check($"One setting converts every structure and preserves the brick count ({matched} structures, {bricks} bricks)",
            matched == scriptedCounts.Count);
        Check("Unconnected rows remain three separate bodies in the tower and four in the pyramid",
            props.Find("Tall tower").GetComponentsInChildren<BrickShift.TestVehicle>().Length == 3 &&
            props.Find("Pyramid").GetComponentsInChildren<BrickShift.TestVehicle>().Length == 4);
        var wall = props.Find("Crash jump wall").GetComponent<BrickShift.TestVehicle>();
        var layoutCache = (System.Collections.IDictionary)type.GetField("trackAssemblies", Hidden).GetValue(game);
        var graph = ((BrickShift.VehicleAssembly[])layoutCache[(36, 16, 1, false)])[0];
        var fragments = typeof(BrickShift.TestVehicle).GetProperty("FragmentCount", Hidden);
        var broken = (System.Collections.ICollection)typeof(BrickShift.TestVehicle)
            .GetProperty("BrokenMounts", Hidden).GetValue(wall);
        Check("Connected track wall uses all 152 bricks and a cyclic attachment graph",
            graph.Parts.Count == 152 && graph.Connections.Count >= graph.Parts.Count && wall != null);

        double started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < 1) yield return null;
        Check("The connected wall withstands its own weight", (int)fragments.GetValue(wall) == 1 && broken.Count == 0);

        var collider = wall.GetComponentsInChildren<UnityEngine.Collider>()[0];
        var bounds = collider.bounds;
        foreach (var shape in wall.GetComponentsInChildren<UnityEngine.Collider>()) bounds.Encapsulate(shape.bounds);
        var projectile = new UnityEngine.GameObject("Physics audit projectile",
            typeof(UnityEngine.SphereCollider), typeof(UnityEngine.Rigidbody));
        projectile.GetComponent<UnityEngine.SphereCollider>().radius = .34f;
        projectile.transform.position = bounds.center - UnityEngine.Vector3.forward * 3;
        shot = projectile.GetComponent<UnityEngine.Rigidbody>();
        shot.mass = 4;
        shot.useGravity = false;
        shot.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
        shot.linearVelocity = UnityEngine.Vector3.forward * 70;

        started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < .17) yield return null;
        int first = (int)fragments.GetValue(wall);
        while (UnityEngine.Time.fixedTimeAsDouble - started < .6) yield return null;
        UnityEngine.Object.Destroy(projectile);
        while (UnityEngine.Time.fixedTimeAsDouble - started < 1.5) yield return null;
        int last = (int)fragments.GetValue(wall);
        Check($"Impact damages local attachments (early fragments {first}, later {last}, broken mounts {broken.Count})",
            last >= first && last < graph.Parts.Count && broken.Count > 0 && broken.Count < graph.Connections.Count);
        game.ResetRun();
        var rebuilt = ((UnityEngine.Transform)type.GetField("looseParts", Hidden).GetValue(game))
            .Find("Crash jump wall").GetComponent<BrickShift.TestVehicle>();
        Check("Reset rebuilds an intact connected wall", (int)fragments.GetValue(rebuilt) == 1);
        Check("Reset reuses the same immutable attachment layout",
            System.Object.ReferenceEquals(graph, ((BrickShift.VehicleAssembly[])layoutCache[(36, 16, 1, false)])[0]));

        var fixtureProps = (UnityEngine.Transform)type.GetField("looseParts", Hidden).GetValue(game);
        var buildStack = type.GetMethod("BreakableStack", Hidden);
        const int futureStackCount = 108;
        int firstFixture = fixtureProps.childCount;
        int cachedBefore = layoutCache.Count;
        try
        {
            for (int i = 0; i < futureStackCount; i++)
                buildStack.Invoke(game, new object[] { "Scale fixture",
                    new UnityEngine.Vector3(i % 12 * 4, 0, 1000 + i / 12 * 4), 4, 3, 1, false, 0f });
            int converted = 0;
            for (int i = firstFixture; i < fixtureProps.childCount; i++)
                if (fixtureProps.GetChild(i).GetComponent<BrickShift.TestVehicle>() != null) converted++;
            Check("All 108 scale fixtures use the same setting and share one cached layout",
                converted == futureStackCount && layoutCache.Count == cachedBefore + 1);
        }
        finally
        {
            for (int i = firstFixture; i < fixtureProps.childCount; i++)
                UnityEngine.Object.Destroy(fixtureProps.GetChild(i).gameObject);
        }
        game.ReturnToBench();
        yield return null;

        var pairRoot = new UnityEngine.GameObject("Pull-out fixture");
        try
        {
            pairRoot.transform.position = new UnityEngine.Vector3(0, 3, 1000);
            var pairVehicle = pairRoot.AddComponent<BrickShift.TestVehicle>();
            var vehicleType = typeof(BrickShift.TestVehicle);
            vehicleType.GetMethod("Assemble", Hidden).Invoke(pairVehicle, new object[]
            {
                pair, type.GetField("art", Hidden).GetValue(game), false, true, .008f,
                UnityEngine.Quaternion.identity, null
            });
            vehicleType.GetMethod("Strike", Hidden).Invoke(pairVehicle,
                new object[] { 2, UnityEngine.Vector3.zero, UnityEngine.Vector3.up, 20f });
            Check("A severed stud creates two independent rigid bodies",
                (int)fragments.GetValue(pairVehicle) == 2 &&
                pairRoot.GetComponentsInChildren<UnityEngine.Rigidbody>().Length == 2);
        }
        finally { UnityEngine.Object.Destroy(pairRoot); }

        var floor = new UnityEngine.GameObject("Sleep fixture floor", typeof(UnityEngine.BoxCollider));
        var loose = new UnityEngine.GameObject("Sleep fixture", typeof(UnityEngine.BoxCollider), typeof(UnityEngine.Rigidbody));
        var observer = new UnityEngine.GameObject("Sleep fixture observer", typeof(UnityEngine.Rigidbody));
        try
        {
            var origin = new UnityEngine.Vector3(0, 0, 1000);
            floor.transform.position = origin - UnityEngine.Vector3.up * .5f;
            floor.GetComponent<UnityEngine.BoxCollider>().size = new UnityEngine.Vector3(8, 1, 8);
            loose.transform.position = origin + UnityEngine.Vector3.up * .2f;
            var box = loose.GetComponent<UnityEngine.BoxCollider>();
            box.size = UnityEngine.Vector3.one * .4f;
            var body = loose.GetComponent<UnityEngine.Rigidbody>();
            body.sleepThreshold = 0;
            var viewer = observer.GetComponent<UnityEngine.Rigidbody>();
            viewer.isKinematic = true;
            viewer.position = origin + UnityEngine.Vector3.right * 30;
            var policyType = type.Assembly.GetType("BrickShift.TrackDebrisSleep");
            object policy = System.Activator.CreateInstance(policyType, nonPublic: true);
            policyType.GetMethod("Add", Hidden).Invoke(policy, new object[] { body, box });
            var tick = policyType.GetMethod("Tick", Hidden);
            var tickArgs = new object[] { viewer, type.GetField("view", Hidden).GetValue(game) };
            prefsType.GetField("DebrisSleep").SetValue(prefs, 0);
            double elapsed = UnityEngine.Time.fixedTimeAsDouble;
            var fixedStep = new UnityEngine.WaitForFixedUpdate();
            while (UnityEngine.Time.fixedTimeAsDouble - elapsed < .9)
            {
                yield return fixedStep;
                tick.Invoke(policy, tickArgs);
            }
            Check("Native setting leaves the fixture to PhysX", !body.IsSleeping());
            prefsType.GetField("DebrisSleep").SetValue(prefs, 2);
            elapsed = UnityEngine.Time.fixedTimeAsDouble;
            while (UnityEngine.Time.fixedTimeAsDouble - elapsed < .7)
            {
                yield return fixedStep;
                tick.Invoke(policy, tickArgs);
            }
            Check("Earlier setting sleeps a stable supported body within 0.7 seconds", body.IsSleeping());
        }
        finally
        {
            UnityEngine.Object.Destroy(floor);
            UnityEngine.Object.Destroy(loose);
            UnityEngine.Object.Destroy(observer);
        }
    }
    finally
    {
        if (shot != null) UnityEngine.Object.Destroy(shot.gameObject);
        game.ReturnToBench();
        UnityEngine.Application.runInBackground = background;
        for (int i = 0; i < fields.Length; i++) prefsType.GetField(fields[i]).SetValue(prefs, saved[i]);
        System.IO.File.WriteAllLines(output, lines);
    }

    void Check(string name, bool pass) => lines.Add((pass ? "PASS " : "FAIL ") + name);
}

int TestLoads(BrickShift.VehicleAssembly assembly, float force, bool both)
{
    var index = new System.Collections.Generic.Dictionary<int, int>();
    var members = new System.Collections.Generic.List<int>();
    for (int i = 0; i < assembly.Parts.Count; i++)
    {
        index.Add(assembly.Parts[i].Id, i);
        members.Add(i);
    }
    using var solver = (System.IDisposable)System.Activator.CreateInstance(solverType, new object[] { assembly, index });
    var loads = (System.Collections.IList)System.Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(loadType));
    var failures = (System.Collections.IList)System.Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(fastenerType));
    loads.Add(System.Activator.CreateInstance(loadType, 1, UnityEngine.Vector3.up * force, UnityEngine.Vector3.zero));
    if (both) loads.Add(System.Activator.CreateInstance(loadType, 0, UnityEngine.Vector3.up * force, UnityEngine.Vector3.zero));
    solverType.GetMethod("Resolve").Invoke(solver, new object[] { members, loads, 1f, failures });
    return failures.Count;
}
