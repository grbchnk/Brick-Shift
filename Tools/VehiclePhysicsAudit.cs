// Run through Invoke-VehiclePhysicsAudit.ps1 while the Unity Editor is in Play Mode.
// The tests use production vehicles and controls in a local physics scene.
if (!UnityEngine.Application.isPlaying)
    throw new System.InvalidOperationException("Enter Play Mode before running the vehicle audit.");
const float dt = .005f;
const float scale = 50;
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
var runtime = typeof(BrickShift.TestVehicle).Assembly;
var artType = runtime.GetType("BrickShift.WorkshopArt");
var art = System.Activator.CreateInstance(artType, new object[] {
    UnityEngine.Shader.Find("Universal Render Pipeline/Lit"), UnityEngine.Shader.Find("Universal Render Pipeline/Unlit")
});
var presetType = runtime.GetType("BrickShift.VehiclePreset");
var createPreset = runtime.GetType("BrickShift.VehiclePresets").GetMethod("Create");
var testScene = UnityEngine.SceneManagement.SceneManager.CreateScene("Vehicle audit",
    new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
var scenePhysics = UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(testScene);
var result = new System.Collections.Generic.List<object>();
var origin = new UnityEngine.Vector3(0, 0, 1000);
bool savedPatch = UnityEngine.Physics.improvedPatchFriction;
var savedGravity = UnityEngine.Physics.gravity;
float savedDt = UnityEngine.Time.fixedDeltaTime;
try
{
    UnityEngine.Physics.gravity = UnityEngine.Vector3.down * (9.81f * scale);
    UnityEngine.Time.fixedDeltaTime = dt;
    // Keep the historical two-solver matrix available for longer offline runs.
    bool raceChecks = true;
    foreach (bool improved in raceChecks ? new[] {true} : new[] {false, true})
    {
        UnityEngine.Physics.improvedPatchFriction = improved;
        var starter = BrickShift.VehicleAssembly.Starter();
        Test("Starter", starter, BrickShift.TrackSurface.Asphalt, 0, 0, "power");
        if (raceChecks)
        {
            var road = BrickShift.TrackSurface.Asphalt;
            foreach (var ground in new[] {road, BrickShift.TrackSurface.Grass, BrickShift.TrackSurface.Glass})
                Test("Starter", starter, ground, 0, 1, "launch");
            Test("Sprint", Build(2.5f, BrickShift.PartKind.SprintAxle, BrickShift.PartKind.Wheel, "launch"),
                road, 0, 1, "launch");
            foreach (float speed in new[] {.35f, 1.3f, 2.4f})
                Test("Starter", starter, road, speed, 1, "power turn");
            Test("Starter", starter, road, 2.4f, 1, "flick");
            var prefs = runtime.GetType("BrickShift.GamePreferences");
            var settings = prefs.GetProperty("Current", flags | System.Reflection.BindingFlags.Static).GetValue(null);
            var torque = prefs.GetField("MaxSteeringTorque", flags);
            var original = torque.GetValue(settings);
            try
            {
                foreach (float effort in new[] {.5f, 6f})
                {
                    torque.SetValue(settings, effort);
                    Test(effort < 1 ? "Light steering" : "Strong steering", starter, road, 2.4f, 1, "power turn");
                }
            }
            finally { torque.SetValue(settings, original); }
            foreach (var axle in new[] {BrickShift.PartKind.Axle, BrickShift.PartKind.PowerAxle, BrickShift.PartKind.SprintAxle})
                Test(axle.ToString(), Build(2.5f, axle, BrickShift.PartKind.Wheel, "split"), road, 0, 0, "split");
            int drift = System.Array.FindIndex(BrickShift.PartSpec.Catalog, p => p.AxleTuning.Class == BrickShift.DriveClass.Drift &&
                p.Bounds.size.x > 3 * BrickShift.PartSpec.Stud && p.Bounds.size.z < 1.1f * BrickShift.PartSpec.Stud);
            if (drift >= 0)
            {
                var driftCar = Build(2.5f, (BrickShift.PartKind)drift, BrickShift.PartKind.Wheel, "drift");
                Test("Drift", driftCar, road, 0, 0, "split");
                Test("Drift", driftCar, road, 1.7f, 1, "flick");
            }
            int fourPins = System.Array.FindIndex(BrickShift.PartSpec.Catalog, p =>
                p.AxleTuning.Class == BrickShift.DriveClass.Drift &&
                System.Linq.Enumerable.Count(p.Mounts, m => m.Kind == BrickShift.MountKind.AxlePin) == 4);
            if (fourPins >= 0)
            {
                var car = new BrickShift.VehicleAssembly();
                var holder = car.NewPart((BrickShift.PartKind)fourPins);
                if (!car.Place(holder)) throw new System.Exception("Four-pin base rejected");
                for (int i = 0; i < holder.Spec.Mounts.Count; i++)
                {
                    var pin = holder.WorldMount(i);
                    if (pin.Kind != BrickShift.MountKind.AxlePin) continue;
                    bool placed = false;
                    foreach (var wheel in car.SnapsAt(car.NewPart(BrickShift.PartKind.MicroSlick), 0, holder.Id, i, pin))
                        if (car.Place(wheel)) { placed = true; break; }
                    if (!placed) throw new System.Exception("Four-pin wheel rejected");
                }
                Test("Four-pin", car, road, 0, .35f, "power turn");
            }
            Test("Balloon", Build(3.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.BalloonWheel, "low"),
                road, 1.3f, 0, "bumps");
            foreach (var tire in new[] {BrickShift.PartKind.LargeWagonWheel, BrickShift.PartKind.SlickWheel, BrickShift.PartKind.GravelWheel})
                Test(tire.ToString(), Build(2.5f, BrickShift.PartKind.Axle, tire, "test"), road, 1.3f, 1, "coast");
            foreach (float v in new[] {.35f, 1.7f})
            foreach (float steer in new[] {.25f, -.25f, 1f})
                Test("Starter", starter, road, v, steer, "coast");
            Test("Starter", starter, road, 1.3f, 1, "hand");
            Test("Starter", starter, road, 1.3f, 0, "brake");
            Test("Starter", starter, road, 1.3f, 0, "reverse brake");
            Test("top-heavy", Build(2.5f, BrickShift.PartKind.NarrowAxle, BrickShift.PartKind.Wheel, "high",
                BrickShift.PartKind.Brick28, 9), road, 1.7f, 1, "coast");
            Test("Starter", starter, road, 1.3f, 0, "jump", driveUp: true);
            Test("Starter", starter, road, 1.3f, 0, "bumps");
            foreach (var ground in new[] {road, BrickShift.TrackSurface.Grass, BrickShift.TrackSurface.Glass})
                Test("Starter", starter, ground, 1.3f, .35f, "power turn");
            foreach (var layout in new[] {"six", "low", "high", "narrow", "long", "three", "small", "offroad"})
            {
                var car = Build(layout is "long" or "offroad" or "six" ? 3.5f : 2.5f,
                    layout == "narrow" ? BrickShift.PartKind.NarrowAxle : BrickShift.PartKind.Axle,
                    layout is "small" or "six" ? BrickShift.PartKind.SmallWheel :
                    layout == "offroad" ? BrickShift.PartKind.OffroadWheel : BrickShift.PartKind.Wheel,
                    layout == "narrow" ? "high" : layout,
                    layout == "narrow" ? BrickShift.PartKind.Brick28 : BrickShift.PartKind.Chassis);
                Test(layout, car, road, 0, 0, "power");
                Test(layout, car, road, 1.3f, .35f, "coast");
                Test(layout, car, road, 1.3f, 0, "brake");
            }
            continue;
        }
        foreach (var surface in new[] {BrickShift.TrackSurface.Asphalt, BrickShift.TrackSurface.Grass, BrickShift.TrackSurface.Sand})
        foreach (float direction in new[] {-1f, 1f})
            Test("Starter", starter, surface, 1.3f, direction, "power turn", driveUp: true);
        foreach (float direction in new[] {-1f, 1f})
        foreach (float lead in new[] {0f, .08f, .16f})
        foreach (float speed in new[] {1.3f, 1.7f})
            Test("Starter under power", starter, BrickShift.TrackSurface.Asphalt, speed, direction, "hand", lead, true);
        Test("top-heavy", Build(2.5f, BrickShift.PartKind.NarrowAxle, BrickShift.PartKind.Wheel, "high",
            BrickShift.PartKind.Brick28, 9), BrickShift.TrackSurface.Asphalt, 1.7f, 1, "coast");
        foreach (string model in new[] {"Starter", "Racer", "Van", "Patrol"})
        {
            var car = model == "Starter" ? BrickShift.VehicleAssembly.Starter() :
                (BrickShift.VehicleAssembly)createPreset.Invoke(null, new[] {System.Enum.Parse(presetType, model)});
            foreach (float speed in new[] {.35f, .8f, 1.3f, 1.7f})
                Test(model, car, BrickShift.TrackSurface.Asphalt, speed, 1, "coast");
            Test(model, car, BrickShift.TrackSurface.Asphalt, 1.3f, 0, "hand");
            Test(model, car, BrickShift.TrackSurface.Asphalt, 1.3f, 1, "hand");
            Test(model, car, BrickShift.TrackSurface.Asphalt, 1.3f, 0, "brake");
            Test(model, car, BrickShift.TrackSurface.Asphalt, 1.3f, 1, "brake");
        }

        var standard = Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "plastic");
        foreach (var item in new[] {
            ("control", standard, BrickShift.TrackSurface.Asphalt),
            ("mass low", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "low"), BrickShift.TrackSurface.Asphalt),
            ("mass high", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "high"), BrickShift.TrackSurface.Asphalt),
            ("mass rear", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "rear"), BrickShift.TrackSurface.Asphalt),
            ("mass front", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "front"), BrickShift.TrackSurface.Asphalt),
            ("wide frame", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "plastic", BrickShift.PartKind.Brick28), BrickShift.TrackSurface.Asphalt),
            ("narrow frame", Build(2.5f, BrickShift.PartKind.NarrowAxle, BrickShift.PartKind.Wheel, "plastic", BrickShift.PartKind.Brick28), BrickShift.TrackSurface.Asphalt),
            ("long", Build(3.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.Wheel, "plastic"), BrickShift.TrackSurface.Asphalt),

            ("small street", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.SmallWheel, "plastic"), BrickShift.TrackSurface.Asphalt),
            ("slick", Build(2.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.SlickWheel, "plastic"), BrickShift.TrackSurface.Asphalt),
            ("offroad", Build(3.5f, BrickShift.PartKind.Axle, BrickShift.PartKind.OffroadWheel, "plastic"), BrickShift.TrackSurface.Asphalt),
            ("dirt", standard, BrickShift.TrackSurface.Dirt),
            ("sand", standard, BrickShift.TrackSurface.Sand),
            ("grass", standard, BrickShift.TrackSurface.Grass),
            ("glass", standard, BrickShift.TrackSurface.Glass)
        })
        {
            Test(item.Item1, item.Item2, item.Item3, 0, 0, "power");
            Test(item.Item1, item.Item2, item.Item3, 1.3f, 1, "coast");
            Test(item.Item1, item.Item2, item.Item3, 1.3f, 0, "hand");
            Test(item.Item1, item.Item2, item.Item3, 1.3f, 1, "hand");
            Test(item.Item1, item.Item2, item.Item3, 1.3f, 0, "brake");
        }
    }
}
finally
{
    UnityEngine.Physics.improvedPatchFriction = savedPatch;
    UnityEngine.Physics.gravity = savedGravity;
    UnityEngine.Time.fixedDeltaTime = savedDt;
    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(testScene);
    artType.GetMethod("Dispose").Invoke(art, null);
}
return result;

BrickShift.VehicleAssembly Build(float halfBase, BrickShift.PartKind axle, BrickShift.PartKind tire, string weights, BrickShift.PartKind frame = BrickShift.PartKind.Chassis, int layers = 2)
{
    var car = new BrickShift.VehicleAssembly();
    Put(frame, 0, 0, 0);
    float top = BrickShift.PartSpec.Catalog[(int)frame].Bounds.size.y / BrickShift.PartSpec.Plate;
    foreach (int side in weights == "six" ? new[] {-1, 0, 1} : new[] {-1, 1})
    {
        float z = side == 0 ? -.5f : side * halfBase;
        Put(axle, 0, -1, z);
        var axleSpec = BrickShift.PartSpec.Catalog[(int)axle];
        var tireSpec = BrickShift.PartSpec.Catalog[(int)tire];
        var pin = System.Linq.Enumerable.First(axleSpec.Mounts, m => m.Kind == BrickShift.MountKind.AxlePin && m.Normal.x > 0);
        float wheelX = (pin.Position.x + tireSpec.TireWidth / 2 - .05f) / BrickShift.PartSpec.Stud;
        float wheelY = -1 + pin.Position.y / BrickShift.PartSpec.Plate;
        var role = side > 0 ? BrickShift.WheelRole.Steering :
            side == 0 ? BrickShift.WheelRole.Free : BrickShift.WheelRole.Driven;
        Put(tire, -wheelX, wheelY, z, role);
        if (weights != "three" || side < 0) Put(tire, wheelX, wheelY, z, role);
    }
    for (int layer = 0; layer < layers; layer++)
    foreach (int side in new[] {-1, 1})
    foreach (int end in new[] {-1, 1})
    {
        bool heavy = weights == "low" && layer == 0 || weights == "high" && layer == layers - 1 ||
            weights == "rear" && end < 0 || weights == "front" && end > 0;
        Put(heavy ? BrickShift.PartKind.Ballast : BrickShift.PartKind.Brick,
            side * .5f, top + layer * 3, end * 1.5f);
    }
    return car;

    void Put(BrickShift.PartKind kind, float x, float y, float z, BrickShift.WheelRole role = BrickShift.WheelRole.Free)
    {
        var position = new UnityEngine.Vector3(x * BrickShift.PartSpec.Stud, y * BrickShift.PartSpec.Plate - (BrickShift.PartSpec.Catalog[(int)kind].Shape == BrickShift.PartShape.Tire ? BrickShift.PartSpec.Catalog[(int)axle].Bounds.min.y : BrickShift.PartSpec.Catalog[(int)kind].Bounds.min.y), z * BrickShift.PartSpec.Stud);
        if (!car.Place(car.NewPart(kind, role).At(position, UnityEngine.Quaternion.identity)))
            throw new System.InvalidOperationException($"Could not place {kind} at {position}");
    }
}

void Test(string name, BrickShift.VehicleAssembly car, BrickShift.TrackSurface surface, float speed, float steering, string mode, float lead = 0, bool driveUp = false)
{
    var lane = new UnityEngine.GameObject("Audit lane");
    var root = new UnityEngine.GameObject(name);
    try
    {
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lane, testScene);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, testScene);
        lane.transform.position = origin + UnityEngine.Vector3.down;
        var collider = lane.AddComponent<UnityEngine.BoxCollider>();
        collider.size = new UnityEngine.Vector3(1000, 2, 1000);
        if (mode == "split")
        {
            collider.center = UnityEngine.Vector3.left * 500;
            var right = new UnityEngine.GameObject("Glass");
            right.transform.SetParent(lane.transform, false);
            right.transform.localPosition = UnityEngine.Vector3.right * 500;
            var ice = right.AddComponent<UnityEngine.BoxCollider>();
            ice.size = collider.size;
            artType.GetMethod("Ground", flags).Invoke(art, new object[] {ice, BrickShift.TrackSurface.Glass});
        }
        artType.GetMethod("Ground", flags).Invoke(art, new object[] {collider, surface});
        if (mode == "bumps")
            for (int k = 1; k <= 3; k++)
            {
                var step = new UnityEngine.GameObject("2 mm ridge");
                step.transform.SetParent(lane.transform, false);
                step.transform.localPosition = new UnityEngine.Vector3(0, 1, k * 6);
                var box = step.AddComponent<UnityEngine.BoxCollider>();
                box.size = new UnityEngine.Vector3(20, .2f, .6f);
                artType.GetMethod("Ground", flags).Invoke(art, new object[] {box, surface});
            }
        root.transform.position = origin;
        var vehicle = root.AddComponent<BrickShift.TestVehicle>();
        var type = typeof(BrickShift.TestVehicle);
        type.GetMethod("Assemble", flags).Invoke(vehicle, new object[] {
            car, art, false, false, .03f, UnityEngine.Quaternion.identity, null
        });
        var resolve = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), vehicle, type.GetMethod("ResolvePendingImpacts", flags));
        var all = root.GetComponentsInChildren<UnityEngine.Rigidbody>();
        var pivots = root.GetComponentsInChildren<UnityEngine.ConfigurableJoint>();
        var elapsed = new System.Diagnostics.Stopwatch();
        int steps = 0;
        var wheels = root.GetComponentsInChildren<BrickShift.TireContact>();
        var squash = typeof(BrickShift.TireContact).GetProperty("CompressionMm", flags);
        var wheelBodies = System.Array.ConvertAll(wheels, w => w.GetComponent<UnityEngine.Rigidbody>());
        var wheelParts = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(car.Parts, p => p.IsWheel));
        UnityEngine.Physics.SyncTransforms();
        for (int i = 0; i < 50; i++) Step(0, 0, false, false);
        var body = vehicle.Body;
        var neutral = System.Array.ConvertAll(pivots, p => UnityEngine.Quaternion.Inverse(body.rotation) * p.transform.rotation);
        var initialForward = Flat(body.rotation * UnityEngine.Vector3.forward).normalized;
        float centerHeight = 0;
        foreach (var rb in all) centerHeight += (rb.worldCenterOfMass.y - origin.y) * rb.mass * 1000 / scale;
        centerHeight /= car.Mass * .001f;
        float mmBase = 0, mmTrack = 0;
        foreach (var a in wheelBodies)
        foreach (var b in wheelBodies)
        {
            mmBase = UnityEngine.Mathf.Max(mmBase, UnityEngine.Mathf.Abs(a.position.z - b.position.z) * 1000 / scale);
            mmTrack = UnityEngine.Mathf.Max(mmTrack, UnityEngine.Mathf.Abs(a.position.x - b.position.x) * 1000 / scale);
        }
        if (driveUp)
        {
            for (int i = 0; i < 600 && Flat(body.linearVelocity).magnitude < speed * scale; i++)
                Step(1, 0, false, false);
            for (int i = 0; i < UnityEngine.Mathf.RoundToInt(lead / dt); i++)
                Step(1, steering, false, false);
        }
        else
        {
            float initialSpeed = mode == "reverse brake" ? -speed : speed;
            foreach (var rb in all)
            {
                rb.linearVelocity = initialForward * (initialSpeed * scale);
                rb.angularVelocity = UnityEngine.Vector3.zero;
            }
            for (int w = 0; w < wheelParts.Length; w++)
            {
                var rb = wheelBodies[w];
                var axis = rb.rotation * UnityEngine.Vector3.right;
                rb.angularVelocity = axis * (initialSpeed * scale / wheelParts[w].Spec.Radius);
            }
        }
        if (mode == "launch")
            for (int i = 0; i < 140; i++) Step(0, steering, false, false);
        var startPosition = body.position;
        if (mode == "jump")
            foreach (var rb in all) rb.linearVelocity += UnityEngine.Vector3.up * scale;
        var startForward = Flat(body.rotation * UnityEngine.Vector3.forward).normalized;
        float actualSpeed = Flat(body.linearVelocity).magnitude / scale;
        float startContacts = vehicle.GroundedWheels;
        float path = 0, yaw = 0, heading = 0, maxTilt = 0, maxYawSlip = 0, peakSpeed = actualSpeed, peakLoss = 0;
        float? stop = null, turn90 = null, turn180 = null;
        int minGrounded = wheels.Length;
        var lastPosition = startPosition;
        var lastForward = startForward;
        var lastHeading = actualSpeed > .05f ? Flat(body.linearVelocity) : startForward;
        var snapshots = new System.Collections.Generic.List<object>();
        for (int i = 1; i <= (mode == "power" ? 600 : 240); i++)
        {
            float t = i * dt;
            float priorSpeed = Flat(body.linearVelocity).magnitude / scale;
            Step(mode is "power" or "power turn" or "split" or "launch" ? 1 : mode == "jump" && t > .04f ? -1 : 0,
                mode == "flick" && t > .4f ? -steering : steering,
                mode is "brake" or "reverse brake", mode == "hand" || (mode == "flick" && t < .15f));
            var velocity = Flat(body.linearVelocity);
            float current = velocity.magnitude / scale;
            var forward = Flat(body.rotation * UnityEngine.Vector3.forward).normalized;
            yaw += UnityEngine.Vector3.SignedAngle(lastForward, forward, UnityEngine.Vector3.up);
            lastForward = forward;
            if (current > .05f)
            {
                heading += UnityEngine.Vector3.SignedAngle(lastHeading, velocity, UnityEngine.Vector3.up);
                lastHeading = velocity;
                maxYawSlip = UnityEngine.Mathf.Max(maxYawSlip,
                    UnityEngine.Vector3.Angle(velocity, mode == "reverse brake" ? -forward : forward));
            }
            path += Flat(body.position - lastPosition).magnitude / scale;
            lastPosition = body.position;
            maxTilt = UnityEngine.Mathf.Max(maxTilt, UnityEngine.Vector3.Angle(body.rotation * UnityEngine.Vector3.up, UnityEngine.Vector3.up));
            peakLoss = UnityEngine.Mathf.Max(peakLoss, (priorSpeed - current) / dt / 9.81f);
            peakSpeed = UnityEngine.Mathf.Max(peakSpeed, current);
            minGrounded = UnityEngine.Mathf.Min(minGrounded, vehicle.GroundedWheels);
            if (stop == null && speed > 0 && current <= .05f) stop = R(t);
            if (turn90 == null && UnityEngine.Mathf.Abs(yaw) >= 90) turn90 = R(t);
            if (turn180 == null && UnityEngine.Mathf.Abs(yaw) >= 180) turn180 = R(t);
            if (i == 2 || i == 5 || i == 10 || i == 20 || i == 50 || i == 100 || i == 200 || i == 400 || i == 600)
            {
                var treadSpeeds = new float[wheelBodies.Length];
                for (int wheel = 0; wheel < wheelBodies.Length; wheel++)
                {
                    var rb = wheelBodies[wheel];
                    float spin = UnityEngine.Vector3.Dot(rb.angularVelocity, rb.rotation * UnityEngine.Vector3.right);
                    treadSpeeds[wheel] = R(spin * wheelParts[wheel].Spec.Radius / scale);
                }
                var angles = new float[pivots.Length];
                for (int j = 0; j < pivots.Length; j++)
                    angles[j] = R(UnityEngine.Mathf.DeltaAngle(0, (UnityEngine.Quaternion.Inverse(body.rotation) *
                        pivots[j].GetComponent<UnityEngine.Rigidbody>().rotation * UnityEngine.Quaternion.Inverse(neutral[j])).eulerAngles.y));
                var compression = System.Array.ConvertAll(wheels, w => R((float)squash.GetValue(w)));
                snapshots.Add(new { compression, angles, t = R(t), v = R(current), yaw = R(yaw), heading = R(heading), meters = R(path),
                    radius = System.Math.Abs(heading) > 2 ? (float?)R(path / System.Math.Abs(heading * UnityEngine.Mathf.Deg2Rad)) : null,
                    treadSpeeds });
            }
        }
        result.Add(new { improvedPatch = UnityEngine.Physics.improvedPatchFriction, name, surface = surface.ToString(), speed, actualSpeed = R(actualSpeed), steering, mode, lead, driveUp, grams = R(car.Mass), mmBase = R(mmBase),
            mmTrack = R(mmTrack), centerHeight = R(centerHeight), comZ = R(car.CenterOfMass.z * 1000 / scale),
            stepUs = R((float)(elapsed.Elapsed.TotalMilliseconds * 1000 / steps)),
            wheels = wheels.Length, startContacts, minGrounded, endContacts = vehicle.GroundedWheels,
            peakSpeed = R(peakSpeed), peakLoss = R(peakLoss), path = R(path),
            maxTilt = R(maxTilt), maxYawSlip = R(maxYawSlip), stop, turn90, turn180, snapshots });

        void Step(float drive, float steer, bool brake, bool hand)
        {
            elapsed.Start();
            resolve();
            vehicle.ApplyInput(drive, steer, brake, hand);
            scenePhysics.Simulate(dt);
            elapsed.Stop();
            steps++;
        }
    }
    finally
    {
        UnityEngine.Object.DestroyImmediate(root);
        UnityEngine.Object.DestroyImmediate(lane);
    }
}
UnityEngine.Vector3 Flat(UnityEngine.Vector3 value) => new UnityEngine.Vector3(value.x, 0, value.z);
float R(float number) => UnityEngine.Mathf.Round(number * 1000) / 1000;

