// Run in Unity Play Mode through Invoke-VehiclePhysicsAudit.ps1 -AuditScript TrackDebrisRegression.cs.
var game = UnityEngine.Object.FindAnyObjectByType<BrickShift.BrickShiftGame>();
if (!UnityEngine.Application.isPlaying || game == null)
    throw new System.InvalidOperationException("Run the BrickShift scene in Play Mode.");

var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var type = game.GetType();
var policyType = type.Assembly.GetType("BrickShift.TrackDebrisSleep");
var policy = System.Activator.CreateInstance(policyType, nonPublic: true);
var add = policyType.GetMethod("Add", flags);
var tick = policyType.GetMethod("Tick", flags);
var output = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Logs", "TrackDebrisRegression.txt");
game.StartCoroutine(Run());
return "Running debris regression checks; results will be saved to " + output;

System.Collections.IEnumerator Run()
{
    bool background = UnityEngine.Application.runInBackground;
    UnityEngine.Application.runInBackground = true;
    var prefs = type.Assembly.GetType("BrickShift.GamePreferences")
        .GetProperty("Current", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
        .GetValue(null);
    var connected = prefs.GetType().GetField("ConnectedTrackStructures");
    var sleep = prefs.GetType().GetField("DebrisSleep");
    object priorConnected = connected.GetValue(prefs), priorSleep = sleep.GetValue(prefs);
    connected.SetValue(prefs, false);
    sleep.SetValue(prefs, 1);
    var objects = new System.Collections.Generic.List<UnityEngine.GameObject>();
    var checks = new System.Collections.Generic.List<string>();
    var step = new UnityEngine.WaitForFixedUpdate();
    var point = new UnityEngine.Vector3(0, 0, 1000);
    try
    {
        game.ReturnToBench();
        var floor = Box("Floor", point - UnityEngine.Vector3.up * .5f, new UnityEngine.Vector3(16, 1, 16));
        var lower = Brick("Support", point + UnityEngine.Vector3.up * .2f);
        var upper = Brick("Stacked debris", point + UnityEngine.Vector3.up * .6f);
        var near = Brick("Near debris", point + UnityEngine.Vector3.right * 4 + UnityEngine.Vector3.up * .2f);
        var player = new UnityEngine.GameObject("Viewer", typeof(UnityEngine.Rigidbody));
        objects.Add(player);
        var observer = player.GetComponent<UnityEngine.Rigidbody>();
        observer.isKinematic = true;
        observer.position = point + UnityEngine.Vector3.right * 28;
        var camera = (UnityEngine.Camera)type.GetField("view", flags).GetValue(game);
        var args = new object[] { observer, camera };
        double started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < 2)
        {
            yield return step;
            tick.Invoke(policy, args);
        }

        Check("Stable distant bodies sleep", lower.IsSleeping() && upper.IsSleeping());
        Check("Near debris keeps native sleep policy", !near.IsSleeping());
        Check("Sleeping bodies remain dynamic and collidable",
            !lower.isKinematic && lower.detectCollisions && lower.GetComponent<UnityEngine.BoxCollider>().enabled);
        UnityEngine.Vector3 topBefore = upper.position;
        var striker = Brick("Remote striker", point + new UnityEngine.Vector3(-3, .2f, 0), track: false);
        striker.mass = 1;
        striker.useGravity = false;
        striker.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
        striker.linearVelocity = UnityEngine.Vector3.right * 14;
        bool lowerAwake = false, upperAwake = false;
        started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < .9)
        {
            yield return step;
            tick.Invoke(policy, args);
            lowerAwake |= !lower.IsSleeping();
            upperAwake |= !upper.IsSleeping();
        }
        Check("Remote impact wakes directly struck debris", lowerAwake);
        Check("Indirect contact wakes and moves supported debris",
            upperAwake && (upper.position - topBefore).sqrMagnitude > .01f);

        var inAir = Brick("Airborne debris", point + UnityEngine.Vector3.up * 2 + UnityEngine.Vector3.forward * 3);
        inAir.useGravity = false;
        started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < 1.2)
        {
            yield return step;
            tick.Invoke(policy, args);
        }
        Check("Unsupported body stays active", !inAir.IsSleeping());
        inAir.useGravity = true;
        var trackFragment = policyType.GetMethod("TrackFragment", flags) ??
            throw new System.InvalidOperationException("Missing graph fragment registration.");
        {
            var fragments = new UnityEngine.Rigidbody[160];
            var members = new System.Collections.Generic.List<int> { 0 };
            for (int i = 0; i < fragments.Length; i++)
            {
                var piece = Brick("Detached fragment", point + new UnityEngine.Vector3(i, 10, 0), track: false);
                var shapes = new[] { piece.GetComponents<UnityEngine.Collider>() };
                trackFragment.Invoke(policy, new object[] { piece, members, shapes, .35f });
                fragments[i] = piece;
            }
            fragments[0].Sleep();
            yield return step;
            int live = 0;
            foreach (var piece in fragments)
                if (piece != null && piece.gameObject.activeInHierarchy && piece.detectCollisions &&
                    !piece.isKinematic && piece.GetComponent<UnityEngine.BoxCollider>().enabled) live++;
            Check("All 160 detached bodies retain their colliders", live == fragments.Length);
            foreach (var piece in fragments)
                if (piece != null) UnityEngine.Object.Destroy(piece.gameObject);
        }
        UnityEngine.Object.Destroy(floor);
        yield return null;

        game.ReturnToBench();
        game.StartRun();
        var props = (UnityEngine.Transform)type.GetField("looseParts", flags).GetValue(game);
        var graphWall = props?.Find("Crash jump wall") ??
            throw new System.InvalidOperationException("The production track did not start.");
        Check("The main crash wall starts as a graph compound even with scripted obstacles selected",
            graphWall.GetComponent<BrickShift.TestVehicle>() != null &&
            graphWall.GetComponentsInChildren<UnityEngine.Rigidbody>().Length == 1 &&
            graphWall.GetComponentsInChildren<UnityEngine.Collider>().Length == 152);
        started = UnityEngine.Time.fixedTimeAsDouble;
        while (UnityEngine.Time.fixedTimeAsDouble - started < 1.5) yield return step;
        var structure = graphWall.GetComponent<BrickShift.TestVehicle>();
        Check("A placed wall stays intact and asleep on its slab", structure.Body.IsSleeping() &&
            graphWall.GetComponentsInChildren<UnityEngine.Rigidbody>().Length == 1);
        var hit = Brick("Graph impact", graphWall.position + new UnityEngine.Vector3(0, 3.8f, -4), track: false);
        hit.useGravity = false;
        hit.mass = 4;
        hit.linearVelocity = graphWall.forward * 95;
        started = UnityEngine.Time.fixedTimeAsDouble;
        bool woke = false;
        while (UnityEngine.Time.fixedTimeAsDouble - started < .5)
        {
            yield return step;
            woke |= !structure.Body.IsSleeping();
        }
        Check("A real collision wakes and splits the graph without losing bricks", woke &&
            graphWall.GetComponentsInChildren<UnityEngine.Rigidbody>().Length > 1 &&
            graphWall.GetComponentsInChildren<UnityEngine.Collider>().Length == 152);
        UnityEngine.Object.Destroy(hit.gameObject);
        var wall = props.Find("Staggered wall");
        var breakable = (UnityEngine.Component)wall.GetComponent("TrackBreakable");
        var breakableType = breakable.GetType();
        const int expectedPieces = 58;
        Check("The scripted wall has its full compound",
            wall.GetComponentsInChildren<UnityEngine.Collider>().Length == expectedPieces);
        var art = type.GetField("art", flags).GetValue(game);
        var artType = art.GetType();
        foreach (var kind in new[] { BrickShift.PartKind.Brick14, BrickShift.PartKind.Beam, BrickShift.PartKind.Brick,
            BrickShift.PartKind.Brick22, BrickShift.PartKind.Plate12, BrickShift.PartKind.Plate24,
            BrickShift.PartKind.Round, BrickShift.PartKind.RoundPlate22, BrickShift.PartKind.Slope12,
            BrickShift.PartKind.Tile22, BrickShift.PartKind.Brick24 })
        {
            var part = new BrickShift.VehiclePart(0, kind, point + UnityEngine.Vector3.up * 10,
                UnityEngine.Quaternion.Euler(0, 27, 0), BrickShift.WheelRole.Free, BrickShift.PartPaint.Red);
            var original = (UnityEngine.Transform)artType.GetMethod("Part").Invoke(art,
                new object[] { null, part, true, false, false });
            var optimized = (UnityEngine.Transform)artType.GetMethod("TrackBrick", flags).Invoke(art,
                new object[] { null, part });
            objects.Add(original.gameObject);
            objects.Add(optimized.gameObject);
            var originalView = MeshInfo(original);
            var optimizedView = MeshInfo(optimized);
            Check($"{kind} keeps the near-view triangles ({originalView.Indices} / {optimizedView.Indices} indices, " +
                $"{originalView.Renderers} / {optimizedView.Renderers} renderers)", originalView.Indices == optimizedView.Indices);
            var originalBoxes = original.GetComponentsInChildren<UnityEngine.BoxCollider>();
            var optimizedBoxes = optimized.GetComponentsInChildren<UnityEngine.BoxCollider>();
            bool same = originalBoxes.Length == optimizedBoxes.Length;
            for (int i = 0; same && i < originalBoxes.Length; i++)
                same = originalBoxes[i].center == optimizedBoxes[i].center &&
                    originalBoxes[i].size == optimizedBoxes[i].size &&
                    originalBoxes[i].sharedMaterial == optimizedBoxes[i].sharedMaterial;
            Check($"{kind} retains the collider shape and material", same);
            Check($"{kind} matches in a close-up URP render", SameCloseUp(original, optimized));
        }
        var batch = prefs.GetType().GetField("BatchImpactDebris");
        object priorBatch = batch.GetValue(prefs);
        batch.SetValue(prefs, true);
        try
        {
            var prepare = breakableType.GetMethod("PrepareDebris", flags);
            for (int i = 0; i < 10; i++)
            {
                prepare.Invoke(breakable, null);
                yield return null;
            }
            var bounds = wall.GetComponentsInChildren<UnityEngine.Collider>()[0].bounds;
            foreach (var collider in wall.GetComponentsInChildren<UnityEngine.Collider>()) bounds.Encapsulate(collider.bounds);
            var projectile = Brick("Wall impact", bounds.center - wall.forward * 4, track: false);
            projectile.mass = 4;
            projectile.useGravity = false;
            projectile.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
            projectile.linearVelocity = wall.forward * 70;
            started = UnityEngine.Time.fixedTimeAsDouble;
            while (UnityEngine.Time.fixedTimeAsDouble - started < 2)
            {
                yield return step;
                if (projectile != null && UnityEngine.Time.fixedTimeAsDouble - started > .6)
                    UnityEngine.Object.Destroy(projectile.gameObject);
            }
            var bodies = wall.GetComponentsInChildren<UnityEngine.Rigidbody>();
            int released = 0, dynamicColliders = 0;
            foreach (var body in bodies) if (!body.isKinematic) released++;
            foreach (var collider in wall.GetComponentsInChildren<UnityEngine.Collider>())
                if (collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic) dynamicColliders++;
            Check("Prepared and batched wall releases every part",
                released == expectedPieces && dynamicColliders == expectedPieces);
            game.ResetRun();
            Check("Reset replaces the fractured wall with an intact compound",
                !wall.gameObject.activeInHierarchy &&
                ((UnityEngine.Transform)type.GetField("looseParts", flags).GetValue(game)).Find("Staggered wall")
                    .GetComponentsInChildren<UnityEngine.Collider>().Length == expectedPieces);
        }
        finally { batch.SetValue(prefs, priorBatch); }

        game.ReturnToBench();
        var settings = new[] { "ImpactSlowMotion", "ImpactLead", "ImpactSpeed", "Gravity", "GameSpeed", "ModelSize" };
        var rampValues = new object[] { true, .65f, .25f, 9.81f, 1f, 1f };
        var prior = new object[settings.Length];
        for (int i = 0; i < settings.Length; i++)
        {
            var field = prefs.GetType().GetField(settings[i]);
            prior[i] = field.GetValue(prefs);
            field.SetValue(prefs, rampValues[i]);
        }
        try
        {
            game.StartRamp();
            var selectWall = type.GetMethod("SelectRampWall", flags);
            var wallType = selectWall.GetParameters()[0].ParameterType;
            selectWall.Invoke(game, new[] { System.Enum.Parse(wallType, "Cubes") });
            // Finish rebuilding the track and disposing the previous target before the launch.
            for (int i = 0; i < 5; i++) yield return null;
            type.GetMethod("LaunchRamp", flags).Invoke(game, null);
            var rampHit = type.GetProperty("RampHit", flags);
            var playback = type.GetProperty("ImpactPlaybackActive", flags);
            var rampWall = (UnityEngine.Transform)type.GetField("rampWall", flags).GetValue(game);
            var target = rampWall.GetComponent("TrackBreakable");
            var pending = target.GetType().GetProperty("HasPendingDebris", flags);
            var visible = type.GetProperty("RampHitVisible", flags);
            bool sawPlayback = false, impact = false, shown = false;
            double deadline = UnityEngine.Time.realtimeSinceStartupAsDouble + 18;
            while (UnityEngine.Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                bool playing = (bool)playback.GetValue(game);
                sawPlayback |= playing && !(bool)rampHit.GetValue(game);
                impact |= (bool)rampHit.GetValue(game);
                shown |= playing && (bool)visible.GetValue(game);
                if (impact && sawPlayback && !playing && !(bool)pending.GetValue(target)) break;
            }
            int wallBodies = rampWall.GetComponentsInChildren<UnityEngine.Rigidbody>().Length;
            int cubeCount = (int)target.GetType().GetProperty("PieceCount", flags).GetValue(target);
            Check($"Cube wall retains its full debris (hit={impact}, bodies={wallBodies})",
                impact && !(bool)pending.GetValue(target) && wallBodies == cubeCount + 1);
            Check("Buffered replay starts on the ramp approach", sawPlayback);
            Check("The buffered contact is shown and normal rendering resumes", shown &&
                !(bool)playback.GetValue(game) && !rampWall.GetComponentInChildren<UnityEngine.MeshRenderer>().forceRenderingOff);
        }
        finally
        {
            game.ReturnToBench();
            for (int i = 0; i < settings.Length; i++)
                prefs.GetType().GetField(settings[i]).SetValue(prefs, prior[i]);
        }
    }
    finally
    {
        game.ReturnToBench();
        foreach (var item in objects) if (item != null) UnityEngine.Object.Destroy(item);
        UnityEngine.Application.runInBackground = background;
        connected.SetValue(prefs, priorConnected);
        sleep.SetValue(prefs, priorSleep);
        System.IO.File.WriteAllLines(output, checks);
    }

    UnityEngine.GameObject Box(string name, UnityEngine.Vector3 position, UnityEngine.Vector3 size)
    {
        var item = new UnityEngine.GameObject(name, typeof(UnityEngine.BoxCollider));
        objects.Add(item);
        item.transform.position = position;
        item.GetComponent<UnityEngine.BoxCollider>().size = size;
        return item;
    }

    UnityEngine.Rigidbody Brick(string name, UnityEngine.Vector3 position, bool track = true)
    {
        var item = Box(name, position, UnityEngine.Vector3.one * .4f);
        var body = item.AddComponent<UnityEngine.Rigidbody>();
        body.mass = .01f;
        body.sleepThreshold = 0;
        body.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousSpeculative;
        if (track) add.Invoke(policy, new object[] { body, item.GetComponent<UnityEngine.BoxCollider>() });
        return body;
    }

    void Check(string name, bool pass) => checks.Add((pass ? "PASS " : "FAIL ") + name);

    (int Indices, int Renderers) MeshInfo(UnityEngine.Transform root)
    {
        int indices = 0, renderers = 0;
        foreach (var renderer in root.GetComponentsInChildren<UnityEngine.MeshRenderer>())
        {
            if (!renderer.enabled) continue;
            renderers++;
            var mesh = renderer.GetComponent<UnityEngine.MeshFilter>().sharedMesh;
            for (int i = 0; i < mesh.subMeshCount; i++) indices += (int)mesh.GetIndexCount(i);
        }
        return (indices, renderers);
    }

    bool SameCloseUp(UnityEngine.Transform original, UnityEngine.Transform optimized)
    {
        const int size = 192, layer = 29;
        var rig = new UnityEngine.GameObject("Close-up audit camera", typeof(UnityEngine.Camera));
        var view = rig.GetComponent<UnityEngine.Camera>();
        view.enabled = false;
        view.clearFlags = UnityEngine.CameraClearFlags.SolidColor;
        view.backgroundColor = UnityEngine.Color.black;
        view.cullingMask = 1 << layer;
        view.orthographic = true;
        view.orthographicSize = 1.15f;
        view.transform.position = original.position + new UnityEngine.Vector3(2, 1.8f, 3);
        view.transform.LookAt(original.position);
        var target = UnityEngine.RenderTexture.GetTemporary(size, size, 24);
        var pixels = new UnityEngine.Texture2D(size, size, UnityEngine.TextureFormat.RGB24, false);
        var priorTarget = UnityEngine.RenderTexture.active;
        var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target };
        try
        {
            if (!UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(view, request)) return false;
            var before = Render(original);
            var after = Render(optimized);
            int visible = 0, changed = 0;
            for (int i = 0; i < before.Length; i++)
            {
                if (before[i].r + before[i].g + before[i].b > 10) visible++;
                if (System.Math.Abs(before[i].r - after[i].r) > 2 ||
                    System.Math.Abs(before[i].g - after[i].g) > 2 ||
                    System.Math.Abs(before[i].b - after[i].b) > 2) changed++;
            }
            return visible > 100 && changed <= visible * .005f;
        }
        finally
        {
            UnityEngine.RenderTexture.active = priorTarget;
            UnityEngine.RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(pixels);
            UnityEngine.Object.Destroy(rig);
        }

        UnityEngine.Color32[] Render(UnityEngine.Transform root)
        {
            foreach (var renderer in root.GetComponentsInChildren<UnityEngine.MeshRenderer>())
                renderer.gameObject.layer = layer;
            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(view, request);
            UnityEngine.RenderTexture.active = target;
            pixels.ReadPixels(new UnityEngine.Rect(0, 0, size, size), 0, 0);
            root.gameObject.SetActive(false);
            return pixels.GetPixels32();
        }
    }
}
