// Run in Unity Play Mode through Invoke-VehiclePhysicsAudit.ps1 -AuditScript SteeringReleaseAudit.cs.
if (!UnityEngine.Application.isPlaying)
    throw new System.InvalidOperationException("Enter Play Mode first.");
const float dt = .005f;
const float units = 50;
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var type = typeof(BrickShift.TestVehicle);
var artType = type.Assembly.GetType("BrickShift.WorkshopArt");
var art = System.Activator.CreateInstance(artType, new object[] {
    UnityEngine.Shader.Find("Universal Render Pipeline/Lit"), UnityEngine.Shader.Find("Universal Render Pipeline/Unlit")
});
var scene = UnityEngine.SceneManagement.SceneManager.CreateScene("Steering release audit",
    new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
var physics = UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(scene);
var origin = new UnityEngine.Vector3(0, 0, 1000);
var rows = new System.Collections.Generic.List<object>();
float priorStep = UnityEngine.Time.fixedDeltaTime;
var priorGravity = UnityEngine.Physics.gravity;
bool priorFriction = UnityEngine.Physics.improvedPatchFriction;
var scale = type.Assembly.GetType("BrickShift.SimulationScale");
var active = scale.GetProperty("Active", flags);
var previous = active.GetValue(null);
try
{
    var progressive = System.Enum.Parse(type.Assembly.GetType("BrickShift.StudReleaseMode"), "Progressive");
    active.SetValue(null, System.Activator.CreateInstance(scale, flags, null, new object[] {1f, progressive}, null));
    UnityEngine.Time.fixedDeltaTime = dt;
    UnityEngine.Physics.gravity = UnityEngine.Vector3.down * (units * 9.81f);
    UnityEngine.Physics.improvedPatchFriction = true;
    var car = BrickShift.VehicleAssembly.Starter();
    foreach (var road in new[] {BrickShift.TrackSurface.Asphalt, BrickShift.TrackSurface.Grass})
    {
        bool paved = road == BrickShift.TrackSurface.Asphalt;
        foreach (float steer in new[] {1f, -1f})
            Run(road, paved ? 2.35f : 1.3f, steer, paved ? 2f : 1f);
        Run(road, 1.3f, .35f, 1f);
    }
    // A low-speed start on loose ground can enter a different slip regime
    // from a turn initiated after accelerating to cruising speed.
    foreach (var road in new[] {BrickShift.TrackSurface.Dirt, BrickShift.TrackSurface.Glass})
    {
        Run(road, 0, 1, 2);
        Run(road, 0, -1, 2);
        Run(road, .65f, -1, 2);
    }
    foreach (BrickShift.TrackSurface road in System.Enum.GetValues(typeof(BrickShift.TrackSurface)))
        Run(road, 1.3f, 0, 0);
    Run(BrickShift.TrackSurface.Asphalt, 2.35f, 0, 0);

    void Run(BrickShift.TrackSurface road, float target, float steer, float hold)
    {
        var lane = new UnityEngine.GameObject("Isolated lane");
        var root = new UnityEngine.GameObject("Starter");
        try
        {
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lane, scene);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            lane.transform.position = origin + UnityEngine.Vector3.down;
            var floor = lane.AddComponent<UnityEngine.BoxCollider>();
            floor.size = new UnityEngine.Vector3(10000, 2, 10000);
            artType.GetMethod("Ground", flags).Invoke(art, new object[] {floor, road});
            root.transform.position = origin;
            var vehicle = root.AddComponent<BrickShift.TestVehicle>();
            type.GetMethod("Assemble", flags).Invoke(vehicle, new object[] {
                car, art, false, false, .03f, UnityEngine.Quaternion.identity, null
            });
            var resolve = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), vehicle,
                type.GetMethod("ResolvePendingImpacts", flags));
            var body = vehicle.Body;
            UnityEngine.Physics.SyncTransforms();
            for (int i = 0; i < 50; i++) Step(0, 0);
            for (int i = 0; i < 600 && Speed() < target; i++) Step(1, 0);
            float entry = Speed();
            float turnPeak = 0;
            for (int i = 0; i < UnityEngine.Mathf.RoundToInt(hold / dt); i++)
            {
                Step(1, steer);
                turnPeak = UnityEngine.Mathf.Max(turnPeak, UnityEngine.Mathf.Abs(body.angularVelocity.y));
            }
            // Release one input at a time. Never reset wheel speeds or chassis velocity.
            bool coast = steer == 0;
            float seconds = 0, distance = 0, degrees = 0, tailSpin = 0, peakSpin = 0;
            int samples = 0;
            var last = body.position;
            for (int i = 1; i <= (coast ? 8000 : 600); i++)
            {
                Step(coast ? 0 : 1, 0);
                seconds = i * dt;
                distance += UnityEngine.Vector3.ProjectOnPlane(body.position - last, UnityEngine.Vector3.up).magnitude / units;
                last = body.position;
                float spin = body.angularVelocity.y;
                degrees += spin * dt * UnityEngine.Mathf.Rad2Deg;
                peakSpin = UnityEngine.Mathf.Max(peakSpin, UnityEngine.Mathf.Abs(spin));
                if (!coast && i > 500) { tailSpin += UnityEngine.Mathf.Abs(spin); samples++; }
                if (coast && Speed() <= .05f) break;
            }
            float residual = samples > 0 ? tailSpin / samples : 0;
            // A broad regression bound for the default Starter. The old near-lossless
            // drivetrain coasted at ~0.009 g. This is a test only, never a gameplay clamp.
            float deceleration = coast ? (entry * entry - Speed() * Speed()) / (2 * UnityEngine.Mathf.Max(distance, .001f)) : 0;
            rows.Add(new { surface = road.ToString(), target, entry, steer, hold, seconds, distance,
                degrees, turnPeak, peakSpin, residual, deceleration, finalSpeed = Speed(),
                pass = vehicle.GroundedWheels > 0 && (target == 0 || entry > .5f) &&
                    (coast ? Speed() <= .05f && deceleration > .015f * 9.81f : turnPeak > .5f && residual < .5f && Speed() > .5f) });

            float Speed() => UnityEngine.Vector3.ProjectOnPlane(body.linearVelocity, UnityEngine.Vector3.up).magnitude / units;
            void Step(float gas, float turn)
            {
                resolve();
                vehicle.ApplyInput(gas, turn, false);
                physics.Simulate(dt);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(lane);
        }
    }
}
finally
{
    active.SetValue(null, previous);
    UnityEngine.Time.fixedDeltaTime = priorStep;
    UnityEngine.Physics.gravity = priorGravity;
    UnityEngine.Physics.improvedPatchFriction = priorFriction;
    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
    artType.GetMethod("Dispose").Invoke(art, null);
}
return rows;
