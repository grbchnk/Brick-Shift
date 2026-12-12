// Run in Unity Play Mode through Invoke-VehiclePhysicsAudit.ps1 -AuditScript PerformanceAudit.cs.
// This samples the normal PlayerLoop, using the production track and real collision callbacks.
var game = UnityEngine.Object.FindAnyObjectByType<BrickShift.BrickShiftGame>();
if (!UnityEngine.Application.isPlaying || game == null)
    throw new System.InvalidOperationException("Run the BrickShift scene in Play Mode.");

var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var type = game.GetType();
var prefs = type.Assembly.GetType("BrickShift.GamePreferences")
    .GetProperty("Current", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
var step = prefs.GetType().GetField("DrivingPhysicsStepIndex");
var batch = prefs.GetType().GetField("BatchImpactDebris");
var slow = prefs.GetType().GetField("ImpactSlowMotion");
var gameSpeed = prefs.GetType().GetField("GameSpeed");
var gravity = prefs.GetType().GetField("Gravity");
var scale = prefs.GetType().GetField("ModelSize");
var fields = new[] { step, batch, slow, gameSpeed, gravity, scale,
    prefs.GetType().GetField("ConnectedTrackStructures") ?? prefs.GetType().GetField("ConnectedTrackWall"),
    prefs.GetType().GetField("DebrisSleep"), prefs.GetType().GetField("StudRelease") };
var values = new object[] { 4, false, false, 1f, 9.81f, 1f, false, 1, System.Enum.ToObject(fields[8].FieldType, 0) };
// Set true in a separate copy to isolate the four simultaneous hits at four steps/frame.
bool fixedBurst = false;
var output = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Logs",
    fixedBurst ? "FixedBurst.csv" : "PerformanceCapture.csv");
game.StartCoroutine(Run());
return "Capturing three repetitions to " + output;

System.Collections.IEnumerator Run()
{
    bool background = UnityEngine.Application.runInBackground;
    float capture = UnityEngine.Time.captureDeltaTime;
    double previous = 0;
    var prior = new object[fields.Length];
    for (int i = 0; i < fields.Length; i++)
    {
        if (fields[i] == null) continue;
        prior[i] = fields[i].GetValue(prefs);
        fields[i].SetValue(prefs, values[i]);
    }
    UnityEngine.Application.runInBackground = true;
    var samples = new System.Collections.Generic.List<(int Run, string Scenario, string Phase, double SimSeconds,
        float FrameMs, long Loop, long Physics, long Gc, long Draws, long Triangles, long Memory,
        int Awake, int Debris, double GPU, long Graph, long Split, long Sleep)>(12000);
    var timings = new UnityEngine.FrameTiming[1];
    using var graph = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "BrickShift.SolveFastenerGraph");
    using var split = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "BrickShift.SplitFragments");
    using var sleep = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "BrickShift.SampleTrackDebris");
    var wait = new UnityEngine.WaitForEndOfFrame();
    using var loop = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "PlayerLoop");
    using var physics = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Physics, "Physics.Simulate");
    using var gc = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame");
    using var draws = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
    using var triangles = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Triangles Count");
    using var memory = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "Total Used Memory");
    int[] counts = { 0, 0 };
    try
    {
        if (fixedBurst) UnityEngine.Time.captureDeltaTime = .020f;
        game.ReturnToBench();
        game.StartRun(); // Warm production asset and shader caches.
        foreach (var clip in UnityEngine.Resources.LoadAll<UnityEngine.AudioClip>("Audio/Impact")) clip.LoadAudioData();
        for (int j = 0; j < 80; j++) yield return wait;
        game.ReturnToBench();
        yield return wait;
        for (int run = 1; run <= 3; run++)
        foreach (string scenario in fixedBurst ? new[] { "mass" } : new[] { "track", "wall", "mass" })
        {
            game.StartRun();
            var props = (UnityEngine.Transform)type.GetField("looseParts", flags).GetValue(game);
            double origin = UnityEngine.Time.fixedTimeAsDouble;
            while (UnityEngine.Time.fixedTimeAsDouble - origin < 1.5) yield return wait;
            counts = DebrisCounts(props);
            origin = UnityEngine.Time.fixedTimeAsDouble;
            previous = UnityEngine.Time.realtimeSinceStartupAsDouble;
            while (UnityEngine.Time.fixedTimeAsDouble - origin < 1.5)
            {
                yield return wait;
                Record(run, scenario, "idle", origin, counts);
            }

            var projectiles = new System.Collections.Generic.List<UnityEngine.GameObject>();
            if (scenario != "track") Shoot("Crash jump wall");
            if (scenario == "mass")
            {
                Shoot("Staggered wall");
                Shoot("Tall tower");
                Shoot("Pyramid");
            }
            origin = UnityEngine.Time.fixedTimeAsDouble;
            previous = UnityEngine.Time.realtimeSinceStartupAsDouble;
            if (fixedBurst)
            {
                for (int i = 0; i < 100; i++)
                {
                    yield return wait;
                    if (i == 34)
                        foreach (var projectile in projectiles) UnityEngine.Object.Destroy(projectile);
                    // Counts in this mode are snapshots at the ends of the one-second intervals.
                    if (i == 49 || i == 99) counts = DebrisCounts(props);
                    Record(run, scenario, i < 50 ? "burst" : "settling", origin, counts);
                }
                game.ReturnToBench();
                yield return wait;
                continue;
            }
            double nextCount = 0;
            while (UnityEngine.Time.fixedTimeAsDouble - origin < (scenario == "track" ? 1.5 : 10))
            {
                yield return wait;
                double elapsed = UnityEngine.Time.fixedTimeAsDouble - origin;
                if (elapsed >= nextCount)
                {
                    if (elapsed >= .7)
                    {
                        foreach (var projectile in projectiles) UnityEngine.Object.Destroy(projectile);
                        projectiles.Clear();
                    }
                    counts = DebrisCounts(props);
                    nextCount = elapsed + .25;
                    continue; // Exclude the frame containing the audit's hierarchy scan.
                }
                Record(run, scenario, elapsed < 1 ? "burst" : elapsed < 5 ? "settling" : "rest", origin, counts);
            }
            game.ReturnToBench();
            yield return wait;

            void Shoot(string name)
            {
                var wall = props.Find(name);
                var compound = wall.GetComponentsInChildren<UnityEngine.Collider>();
                var bounds = compound[0].bounds;
                foreach (var collider in compound) bounds.Encapsulate(collider.bounds);
                var shot = new UnityEngine.GameObject("Audit projectile", typeof(UnityEngine.SphereCollider), typeof(UnityEngine.Rigidbody));
                var ball = shot.GetComponent<UnityEngine.SphereCollider>();
                ball.radius = .34f;
                shot.transform.position = bounds.center - wall.forward * (bounds.extents.magnitude * .1f + 2.5f);
                var body = shot.GetComponent<UnityEngine.Rigidbody>();
                body.mass = 4;
                body.useGravity = false;
                body.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
                body.linearVelocity = wall.forward * 70;
                projectiles.Add(shot);
            }
        }
        using var writer = new System.IO.StreamWriter(output);
        writer.WriteLine("run,scenario,phase,sim_seconds,frame_ms,player_loop_ms,physics_ms,gc_bytes,draw_calls,triangles,memory_bytes,awake_debris,debris,gpu_ms,graph_ms,split_ms,sleep_ms");
        foreach (var sample in samples)
            writer.WriteLine(System.FormattableString.Invariant(
                $"{sample.Run},{sample.Scenario},{sample.Phase},{sample.SimSeconds:F4},{sample.FrameMs:F4},{sample.Loop * .000001:F4},{sample.Physics * .000001:F4},{sample.Gc},{sample.Draws},{sample.Triangles},{sample.Memory},{sample.Awake},{sample.Debris},{sample.GPU:F4},{sample.Graph * .000001:F4},{sample.Split * .000001:F4},{sample.Sleep * .000001:F4}"));
    }
    finally
    {
        game.ReturnToBench();
        if (fixedBurst) UnityEngine.Time.captureDeltaTime = capture;
        UnityEngine.Application.runInBackground = background;
        for (int i = 0; i < fields.Length; i++) fields[i]?.SetValue(prefs, prior[i]);
    }

    void Record(int run, string scenario, string phase, double origin, int[] count)
    {
        UnityEngine.FrameTimingManager.CaptureFrameTimings();
        double gpu = UnityEngine.FrameTimingManager.GetLatestTimings(1, timings) > 0 ? timings[0].gpuFrameTime : -1;
        double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
        samples.Add((run, scenario, phase, UnityEngine.Time.fixedTimeAsDouble - origin,
            fixedBurst ? (float)((now - previous) * 1000) : UnityEngine.Time.unscaledDeltaTime * 1000,
            Read(loop), Read(physics), Read(gc),
            Read(draws), Read(triangles), Read(memory), count[0], count[1], gpu, Read(graph), Read(split), Read(sleep)));
        previous = now;
    }
}

long Read(Unity.Profiling.ProfilerRecorder recorder) => recorder.Valid ? recorder.LastValue : -1;

int[] DebrisCounts(UnityEngine.Transform props)
{
    int awake = 0, total = 0;
    var bodies = props.GetComponentsInChildren<UnityEngine.Rigidbody>();
    foreach (var body in bodies)
    {
        if (body.isKinematic || (body.GetComponent("BrickImpactAudio") == null && body.name != "Detached fragment")) continue;
        total++;
        if (!body.IsSleeping()) awake++;
    }
    return new[] { awake, total };
}
