// Play Mode, BrickShift scene. Uses the same track builder, contact receivers and solver as a run.
var game = UnityEngine.Object.FindAnyObjectByType<BrickShift.BrickShiftGame>();
if (!UnityEngine.Application.isPlaying || game == null) throw new System.InvalidOperationException("Enter Play Mode.");
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var type = game.GetType();
var prefs = type.Assembly.GetType("BrickShift.GamePreferences")
    .GetProperty("Current", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
var names = new[] { "DrivingPhysicsStepIndex", "BatchImpactDebris", "ImpactSlowMotion", "GameSpeed",
    "Gravity", "ModelSize", "ConnectedTrackStructures", "DebrisSleep", "StudRelease" };
var values = new object[] { 4, false, false, 1f, 9.81f, 1f, true, 1,
    System.Enum.ToObject(prefs.GetType().GetField("StudRelease").FieldType, 0) };
var output = System.IO.Path.GetFullPath("Logs/StructureStress.csv");
game.StartCoroutine(Run());
return output;

System.Collections.IEnumerator Run()
{
    var prior = new object[names.Length];
    float capture = UnityEngine.Time.captureDeltaTime;
    var wait = new UnityEngine.WaitForEndOfFrame();
    using var physics = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Physics, "Physics.Simulate");
    using var graph = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "BrickShift.SolveFastenerGraph");
    using var split = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "BrickShift.SplitFragments");
    using var gc = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame");
    using var loop = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "PlayerLoop");
    var rows = new System.Collections.Generic.List<string>();
    rows.Add("run,phase,frame,frame_ms,physics_ms,graph_ms,split_ms,loop_ms,gc_bytes,bodies,awake,shapes,broken,mass,build_ms,build_bytes");
    try
    {
        game.ReturnToBench();
        for (int i = 0; i < names.Length; i++)
        {
            var field = prefs.GetType().GetField(names[i]);
            prior[i] = field.GetValue(prefs);
            field.SetValue(prefs, values[i]);
        }
        UnityEngine.Time.captureDeltaTime = .020f;
        game.StartRun();
        for (int i = 0; i < 30; i++) yield return wait;
        game.ReturnToBench();
        yield return wait;
        for (int run = 1; run <= 3; run++)
        {
            game.StartRun();
            var props = (UnityEngine.Transform)type.GetField("looseParts", flags).GetValue(game);
            var build = type.GetMethod("BreakableStack", flags);
            var floor = new UnityEngine.GameObject("Stress floor", typeof(UnityEngine.BoxCollider));
            floor.transform.SetParent(props, false);
            floor.transform.localPosition = new UnityEngine.Vector3(0, -1, 1000);
            floor.GetComponent<UnityEngine.BoxCollider>().size = new UnityEngine.Vector3(500, 2, 500);
            var walls = new UnityEngine.Transform[24];
            var broken = new System.Collections.ICollection[24];
            long alloc = System.GC.GetAllocatedBytesForCurrentThread();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < walls.Length; i++)
            {
                var point = new UnityEngine.Vector3((i % 6 - 2.5f) * 32, 0, 1000 + (i / 6 - 1.5f) * 48);
                string name = "Stress " + i;
                build.Invoke(game, new object[] {name, point, 36, 16, 1, false, 0f, true});
                walls[i] = props.Find(name);
                var vehicle = walls[i].GetComponent<BrickShift.TestVehicle>();
                broken[i] = (System.Collections.ICollection)vehicle.GetType().GetProperty("BrokenMounts", flags).GetValue(vehicle);
            }
            UnityEngine.Physics.SyncTransforms();
            double setup = watch.Elapsed.TotalMilliseconds;
            alloc = System.GC.GetAllocatedBytesForCurrentThread() - alloc;
            var samples = new (double ms, long phys, long graph, long split, long loop, long gc)[100];
            foreach (string phase in new[] {"warm", "idle", "burst", "settling", "rest"})
            {
                if (phase == "burst")
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var ball = new UnityEngine.GameObject("Stress impact", typeof(UnityEngine.SphereCollider), typeof(UnityEngine.Rigidbody));
                        ball.transform.SetParent(props, false);
                        ball.transform.position = walls[i].position + new UnityEngine.Vector3(0, 3.8f, -4);
                        ball.GetComponent<UnityEngine.SphereCollider>().radius = 1.1f;
                        var rb = ball.GetComponent<UnityEngine.Rigidbody>();
                        rb.mass = 4;
                        rb.useGravity = false;
                        rb.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
                        rb.linearVelocity = walls[i].forward * 95;
                        UnityEngine.Object.Destroy(ball, .35f);
                    }
                }
                double last = watch.Elapsed.TotalMilliseconds;
                for (int i = 0; i < samples.Length; i++)
                {
                    yield return wait;
                    double now = watch.Elapsed.TotalMilliseconds;
                    samples[i] = (now - last, Read(physics), Read(graph), Read(split), Read(loop), Read(gc));
                    last = now;
                }
                int bodies = 0, awake = 0, shapes = 0, failures = 0;
                double mass = 0;
                for (int i = 0; i < walls.Length; i++)
                {
                    shapes += walls[i].GetComponentsInChildren<UnityEngine.Collider>().Length;
                    failures += broken[i].Count;
                    foreach (var rb in walls[i].GetComponentsInChildren<UnityEngine.Rigidbody>())
                    {
                        bodies++;
                        mass += rb.mass;
                        if (!rb.IsSleeping()) awake++;
                    }
                }
                for (int i = 0; i < samples.Length; i++)
                {
                    var s = samples[i];
                    rows.Add(System.FormattableString.Invariant(
                        $"{run},{phase},{i},{s.ms:F4},{s.phys*1e-6:F4},{s.graph*1e-6:F4},{s.split*1e-6:F4},{s.loop*1e-6:F4},{s.gc},{bodies},{awake},{shapes},{failures},{mass:F6},{setup:F3},{alloc}"));
                }
                System.IO.File.WriteAllLines(output, rows);
            }
            game.ReturnToBench();
            yield return wait;
        }
    }
    finally
    {
        game.ReturnToBench();
        UnityEngine.Time.captureDeltaTime = capture;
        for (int i = 0; i < names.Length; i++)
            if (prior[i] != null) prefs.GetType().GetField(names[i]).SetValue(prefs, prior[i]);
    }
}
long Read(Unity.Profiling.ProfilerRecorder recorder) => recorder.Valid ? recorder.LastValue : -1;
