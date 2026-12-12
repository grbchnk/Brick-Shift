// Run in Unity Play Mode through Invoke-VehiclePhysicsAudit.ps1 -AuditScript VehicleFractureAudit.cs.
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
var scene = UnityEngine.SceneManagement.SceneManager.CreateScene("Fracture audit",
    new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
var physics = UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(scene);
var origin = new UnityEngine.Vector3(0, 0, 1000);
var rows = new System.Collections.Generic.List<object>();
float priorStep = UnityEngine.Time.fixedDeltaTime;
var priorGravity = UnityEngine.Physics.gravity;
bool priorFriction = UnityEngine.Physics.improvedPatchFriction;
try
{
    UnityEngine.Time.fixedDeltaTime = dt;
    UnityEngine.Physics.gravity = UnityEngine.Vector3.down * (units * 9.81f);
    UnityEngine.Physics.improvedPatchFriction = true;
    var floor = Box("Asphalt", origin + UnityEngine.Vector3.down, new UnityEngine.Vector3(4000, 2, 4000));
    artType.GetMethod("Ground", flags).Invoke(art, new object[] { floor, BrickShift.TrackSurface.Asphalt });
    var presetType = type.Assembly.GetType("BrickShift.VehiclePreset");
    var create = type.Assembly.GetType("BrickShift.VehiclePresets").GetMethod("Create", flags);
    foreach (string name in new[] {"Van", "Patrol"})
    {
        var car = (BrickShift.VehicleAssembly)create.Invoke(null, new[] {System.Enum.Parse(presetType, name)});
        Run(name, car, "drive");
        Run(name, car, "wall");
    }
    var heavy = BareChassis();
    for (int i = 0; i < 7; i++) Put(heavy, BrickShift.PartKind.Brick26, 0, 1 + 3*i, 0, false);
    Run("seven 2x6 bricks", heavy, "drive");
    var weak = BareChassis();
    for (int i = 0; i < 24; i++) Put(weak, BrickShift.PartKind.Brick, .5f, 1 + 3*i, -.5f, false);
    Run("24-brick antenna", weak, "drive");
    Run("24-brick antenna", weak, "turn");
    foreach (int layers in new[] {5, 9})
    {
        var car = BareChassis();
        for (int y = 0; y < layers; y++)
        for (int p = 0; p < 4; p++)
        {
            if (y < 2 && (p == 0 || p == 3)) continue;
            float across = 2*p - 3;
            bool rotate = y > 1 && y % 2 == 0;
            Put(car, BrickShift.PartKind.Brick28, rotate ? 0 : across, 1 + 3*y, rotate ? across : 0, rotate);
        }
        Run("interlocked", car, "wall"); // Warm caches and first-use audio.
        for (int i = 0; i < 12; i++) Run("interlocked", car, "wall", i);
        for (int i = 0; i < 12; i++) Run("interlocked", car, "hard wall", i);
    }
    foreach (string name in new[] {"Van", "Patrol"})
    {
        var car = (BrickShift.VehicleAssembly)create.Invoke(null, new[] {System.Enum.Parse(presetType, name)});
        Run(name, car, "hard wall");
        Run(name, car, "weave");
    }
    var tall = BareChassis();
    for (int i = 0; i < 13; i++) Put(tall, BrickShift.PartKind.Brick22, 0, 1 + 3*i, 0, false);
    Run("reinforced tall tower", tall, "turn");
    foreach (bool reinforced in new[] {false, true})
    {
        var car = new BrickShift.VehicleAssembly();
        if (!car.Place(car.NewPart(BrickShift.PartKind.Chassis))) throw new System.InvalidOperationException("No chassis");
        foreach (int side in new[] {-1, 1})
        {
            if (reinforced)
                Put(car, BrickShift.PartKind.Brick22, side, 1, .0f, false);
            else
                Put(car, BrickShift.PartKind.Brick, side * 1.5f, 1, .5f, false);
            Put(car, BrickShift.PartKind.Brick16, side * (reinforced ? 3 : 4), 4, .5f, true);
            for (int layer = 0; layer < 5; layer++)
            for (int p = 0; p < 2; p++)
                Put(car, BrickShift.PartKind.Ballast, side * ((reinforced ? 4.5f : 5.5f) + p), 7 + 3*layer, .5f, false);
        }
        Run(reinforced ? "reinforced cantilevers" : "one-stud cantilevers", car, "parked");
    }
    // Test the production start grid as well as the controlled flat lane.
    var flatScene = scene;
    scene = UnityEngine.SceneManagement.SceneManager.CreateScene("Track spawn audit",
        new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
    try
    {
        physics = UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(scene);
        var track = new UnityEngine.GameObject("Production track");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(track, scene);
        artType.GetMethod("Track", flags).Invoke(art, new object[] {track.transform, null});
        origin = (UnityEngine.Vector3)artType.GetField("TrackStart", flags).GetValue(null);
        foreach (string name in new[] {"Van", "Patrol"})
        {
            var car = (BrickShift.VehicleAssembly)create.Invoke(null, new[] {System.Enum.Parse(presetType, name)});
            Run(name, car, "track spawn");
        }
    }
    finally
    {
        UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
        scene = flatScene;
    }
}
finally
{
    UnityEngine.Time.fixedDeltaTime = priorStep;
    UnityEngine.Physics.gravity = priorGravity;
    UnityEngine.Physics.improvedPatchFriction = priorFriction;
    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
    artType.GetMethod("Dispose").Invoke(art, null);
}
return rows;

BrickShift.VehicleAssembly BareChassis()
{
    // The starter is an editable library model. Its first seven parts need not form a chassis.
    var builder = type.Assembly.GetType("BrickShift.VehiclePresets+Builder");
    var instance = System.Activator.CreateInstance(builder, true);
    builder.GetMethod("Chassis").Invoke(instance, new object[] {
        BrickShift.PartKind.Axle, BrickShift.PartKind.GravelWheel, 3.5f });
    return (BrickShift.VehicleAssembly)builder.GetField("Assembly").GetValue(instance);
}

UnityEngine.BoxCollider Box(string name, UnityEngine.Vector3 position, UnityEngine.Vector3 size)
{
    var obj = new UnityEngine.GameObject(name);
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(obj, scene);
    obj.transform.position = position;
    var collider = obj.AddComponent<UnityEngine.BoxCollider>();
    collider.size = size;
    return collider;
}

void Put(BrickShift.VehicleAssembly car, BrickShift.PartKind kind, float x, int plate, float z, bool rotate)
{
    var spec = BrickShift.PartSpec.Catalog[(int)kind];
    var position = new UnityEngine.Vector3(x * BrickShift.PartSpec.Stud,
        (plate - 1) * BrickShift.PartSpec.Plate + car.Parts[0].Bounds.max.y - spec.Bounds.min.y, z * BrickShift.PartSpec.Stud);
    var part = car.NewPart(kind).At(position, UnityEngine.Quaternion.Euler(0, rotate ? 90 : 0, 0));
    if (!car.Place(part)) throw new System.InvalidOperationException($"Could not place {kind} at {position}");
}

void Run(string name, BrickShift.VehicleAssembly car, string mode, int repeat = -1)
{
    var root = new UnityEngine.GameObject(name);
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
    root.transform.position = origin;
    UnityEngine.BoxCollider wall = null;
    try
    {
        var vehicle = root.AddComponent<BrickShift.TestVehicle>();
        bool trackSpawn = mode == "track spawn";
        var facing = trackSpawn ? (UnityEngine.Quaternion)artType.GetField("TrackStartRotation", flags).GetValue(null) :
            UnityEngine.Quaternion.identity;
        type.GetMethod("Assemble", flags).Invoke(vehicle, new object[] {
            car, art, false, false, null, facing, null
        });
        var resolve = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), vehicle, type.GetMethod("ResolvePendingImpacts", flags));
        var counts = (System.Func<int>)System.Delegate.CreateDelegate(typeof(System.Func<int>), vehicle,
            type.GetProperty("FragmentCount", flags).GetGetMethod(true));
        var broken = (System.Collections.ICollection)type.GetProperty("BrokenMounts", flags).GetValue(vehicle);
        var bodies = root.GetComponentsInChildren<UnityEngine.Rigidbody>();
        var initialCenter = UnityEngine.Quaternion.Inverse(facing) * (vehicle.FollowCenter - vehicle.Body.position);
        var expectedCenter = car.CenterOfMass;
        UnityEngine.Physics.SyncTransforms();
        for (int i = 0; i < 90; i++) Step(0, 0);
        int spawnBroken = broken.Count;
        int spawnFragments = counts();
        float speed = 0, tilt = 0, hubError = 0;
        var hinges = root.GetComponentsInChildren<UnityEngine.HingeJoint>();
        bool collision = mode.EndsWith("wall", System.StringComparison.Ordinal);
        float launch = mode == "hard wall" ? 4.5f : 2.6f;
        double resolvePeak = 0, physicsPeak = 0, stepPeak = 0, resolveTotal = 0, physicsTotal = 0;
        var spikes = new System.Collections.Generic.List<object>();
        int steps = collision || trackSpawn ? 65 : 1600;
        if (collision)
        {
            wall = Box("Impact post", origin + new UnityEngine.Vector3(.25f, 2, 7), new UnityEngine.Vector3(.9f, 4, .45f));
            foreach (var rb in bodies)
            {
                if (!rb.gameObject.activeInHierarchy) continue;
                rb.linearVelocity = UnityEngine.Vector3.forward * (launch * units);
                var contact = rb.GetComponent<BrickShift.TireContact>();
                if (contact != null)
                {
                    var tire = rb.GetComponentInChildren<UnityEngine.Collider>();
                    rb.angularVelocity = rb.rotation * UnityEngine.Vector3.right * (launch * units / tire.bounds.extents.y);
                }
            }
            UnityEngine.Physics.SyncTransforms();
        }
        float ms = 1000f / System.Diagnostics.Stopwatch.Frequency;
        for (int i = 0; i < steps; i++)
        {
            int gcBefore = System.GC.CollectionCount(0);
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            resolve();
            long solve = System.Diagnostics.Stopwatch.GetTimestamp();
            float steer = mode == "turn" && i >= 200 ? 1 : mode == "weave" && i >= 600 ?
                .18f * UnityEngine.Mathf.Sin((i - 600) * dt * 3) : 0;
            vehicle.ApplyInput(collision || trackSpawn || mode == "parked" ? 0 : 1, steer, false, false);
            long before = System.Diagnostics.Stopwatch.GetTimestamp();
            physics.Simulate(dt);
            long end = System.Diagnostics.Stopwatch.GetTimestamp();
            double managed = (solve-start)*ms, simulation = (end-before)*ms;
            if (repeat >= 0 && (end-start)*ms > 25)
                spikes.Add(new {step = i, solveMs = managed, simulateMs = simulation,
                    collections = System.GC.CollectionCount(0) - gcBefore, fragments = counts()});
            resolvePeak = System.Math.Max(resolvePeak, managed);
            physicsPeak = System.Math.Max(physicsPeak, simulation);
            stepPeak = System.Math.Max(stepPeak, (end-start)*ms);
            resolveTotal += managed;
            physicsTotal += simulation;
            speed = UnityEngine.Mathf.Max(speed, vehicle.Speed / units);
            tilt = UnityEngine.Mathf.Max(tilt, UnityEngine.Vector3.Angle(vehicle.Body.rotation * UnityEngine.Vector3.up, UnityEngine.Vector3.up));
            if (!collision)
            {
                foreach (var hinge in hinges)
                {
                    if (!hinge.gameObject.activeInHierarchy || hinge.connectedBody == null) continue;
                    var tire = hinge.GetComponent<UnityEngine.Rigidbody>();
                    var hub = hinge.connectedBody;
                    var a = tire.position + tire.rotation * hinge.anchor;
                    var b = hub.position + hub.rotation * hinge.connectedAnchor;
                    hubError = UnityEngine.Mathf.Max(hubError, (a-b).magnitude);
                }
            }
        }
        resolve();
        int attached = 0, attachedToMain = 0;
        float mass = 0;
        foreach (var rb in root.GetComponentsInChildren<UnityEngine.Rigidbody>())
        {
            mass += rb.mass;
            var hinge = rb.GetComponent<UnityEngine.HingeJoint>();
            if (hinge == null) continue;
            attached++;
            var frame = hinge.connectedBody;
            var swivel = frame.GetComponent<UnityEngine.ConfigurableJoint>();
            if ((swivel == null ? frame : swivel.connectedBody) == vehicle.Body) attachedToMain++;
        }
        var centerAfter = UnityEngine.Quaternion.Inverse(vehicle.Body.rotation) *
            (vehicle.FollowCenter - vehicle.Body.position);
        rows.Add(new {name, mode, repeat, parts = car.Parts.Count, mounts = car.Connections.Count, spawnBroken,
            spawnFragments, broken = broken.Count, fragments = counts(), attached, attachedToMain, peakSpeed = speed, maxTilt = tilt,
            centerHeightMm = initialCenter.y * 1000 / units, centerErrorMm = (initialCenter - expectedCenter).magnitude * 1000 / units,
            centerShiftMm = (centerAfter - initialCenter).magnitude * 1000 / units,
            massErrorGrams = mass * 1000 - car.Mass, hubErrorMm = hubError * 1000 / units,
            resolvePeak, physicsPeak, stepPeak, resolveTotal, physicsTotal, spikes});

        void Step(float drive, float steer)
        {
            resolve();
            vehicle.ApplyInput(drive, steer, false, false);
            physics.Simulate(dt);
        }
    }
    finally
    {
        if (wall != null) UnityEngine.Object.DestroyImmediate(wall.gameObject);
        UnityEngine.Object.DestroyImmediate(root);
    }
}
