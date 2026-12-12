// Run in Unity Play Mode through Invoke-VehiclePhysicsAudit.ps1 -AuditScript WheelReleaseAudit.cs.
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
var scene = UnityEngine.SceneManagement.SceneManager.CreateScene("Wheel release audit",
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
    var floor = Box("Asphalt", origin + UnityEngine.Vector3.down, new UnityEngine.Vector3(4000, 2, 4000));
    artType.GetMethod("Ground", flags).Invoke(art, new object[] { floor, BrickShift.TrackSurface.Asphalt });

    foreach (int axle in new[] { 1, 4 })
    {
        foreach (float force in new[] {0f, 12f, 25f, 70f})
            Run(BareChassis(), axle, force, "single", floor);
        Run(BareChassis(), axle, 25f, "repeat", floor);
        Run(BareChassis(), axle, 70f, "hub", floor);
        Run(BareChassis(), axle, 70f, "drop", floor);
        Run(BareChassis(), axle, 12f, "live", floor);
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


void Run(BrickShift.VehicleAssembly car, int axle, float force, string mode, UnityEngine.BoxCollider floor)
{
    var root = new UnityEngine.GameObject("Release");
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
    root.transform.position = origin;
    try
    {
        var vehicle = root.AddComponent<BrickShift.TestVehicle>();
        type.GetMethod("Assemble", flags).Invoke(vehicle, new object[] {
            car, art, false, false, null, UnityEngine.Quaternion.Euler(0, 27, 0), null
        });
        var views = (UnityEngine.Transform[])type.GetField("partViews", flags).GetValue(vehicle);
        var mount = views[axle];
        var tire = views[axle + 1].GetComponentInParent<UnityEngine.Rigidbody>();
        var bearing = tire.GetComponent<UnityEngine.HingeJoint>();
        var king = bearing.connectedBody.GetComponent<UnityEngine.ConfigurableJoint>();
        UnityEngine.Joint joint = king != null ? (UnityEngine.Joint)king : bearing;
        var local = mount.InverseTransformPoint(vehicle.Body.transform.TransformPoint(joint.connectedAnchor));
        var chassis = vehicle.Body;
        UnityEngine.Physics.SyncTransforms();
        for (int i = 0; i < 60; i++)
        {
            vehicle.ApplyInput(0, .6f, false);
            physics.Simulate(dt);
        }
        type.GetMethod("Strike", flags).Invoke(vehicle, new object[] {
            car.Parts[axle].Id, UnityEngine.Vector3.right * .55f, UnityEngine.Vector3.down, force
        });
        if (mode == "live")
        {
            var resolve = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), vehicle,
                type.GetMethod("ResolvePendingImpacts", flags));
            float peakGap = 0;
            int supported = 0;
            for (int step = 0; step < 240; step++)
            {
                resolve();
                vehicle.ApplyInput(.2f, .4f, false);
                physics.Simulate(dt);
                if (vehicle.GroundedWheels > 0) supported++;
                foreach (var link in root.GetComponentsInChildren<UnityEngine.Joint>())
                {
                    var attached = link.GetComponent<UnityEngine.Rigidbody>();
                    var host = link.connectedBody;
                    var gap = attached.position + attached.rotation * link.anchor -
                        (host.position + host.rotation * link.connectedAnchor);
                    if (step > 20) peakGap = UnityEngine.Mathf.Max(peakGap, gap.magnitude);
                }
            }
            int remaining = root.GetComponentsInChildren<UnityEngine.Joint>().Length;
            rows.Add(new { mode, axle, supported, peakGap, remaining, pass = supported > 0 && peakGap < .02f && remaining > 0 });
            return;
        }
        if (mode == "repeat")
            for (int step = 0; step < 20; step++) physics.Simulate(dt);
        var before = mount.rotation;
        var strike = type.GetMethod("Strike", flags);
        if (mode == "repeat")
            strike.Invoke(vehicle, new object[] {
                car.Parts[axle].Id, UnityEngine.Vector3.right * .55f, UnityEngine.Vector3.down, 70f
            });
        var jump = UnityEngine.Quaternion.Angle(before, mount.rotation);
        var angle = UnityEngine.Quaternion.Angle(mount.localRotation, car.Parts[axle].Rotation);
        bool split = mount.GetComponentInParent<UnityEngine.Rigidbody>() != chassis;
        tire = views[axle + 1].GetComponentInParent<UnityEngine.Rigidbody>();
        var spin = tire.GetComponent<UnityEngine.Joint>();
        if (king == null) joint = spin;
        if (mode == "hub")
        {
            strike.Invoke(vehicle, new object[] {
                car.Parts[axle + 1].Id, UnityEngine.Vector3.zero, UnityEngine.Vector3.left, 100f
            });
            var free = views[axle + 1].GetComponentInParent<UnityEngine.Rigidbody>();
            var other = views[axle + 2].GetComponentInParent<UnityEngine.Joint>();
            physics.Simulate(dt);
            bool released = free != tire && free.GetComponent<UnityEngine.Joint>() == null;
            rows.Add(new { axle, mode, released, other = other != null, split, pass = released && other != null && split });
            return;
        }
        if (!tire.gameObject.activeInHierarchy) throw new System.Exception("Unexpected hub release");
        if (mode == "drop")
        {
            // Let the strike finish, then drop the detached assembly well clear of the car.
            for (int step = 0; step < 80; step++) physics.Simulate(dt);
            var fragment = mount.GetComponentInParent<UnityEngine.Rigidbody>();
            var offset = origin + new UnityEngine.Vector3(10, 4, 0) - fragment.worldCenterOfMass;
            foreach (var rb in root.GetComponentsInChildren<UnityEngine.Rigidbody>())
            {
                var parent = rb;
                while (parent.TryGetComponent<UnityEngine.Joint>(out var link)) parent = link.connectedBody;
                if (parent != fragment) continue;
                rb.position += offset;
                rb.linearVelocity = UnityEngine.Vector3.down * 8;
                rb.angularVelocity = UnityEngine.Vector3.zero;
                rb.WakeUp();
            }
        }
        float yawTravel = 0;
        var initialYaw = UnityEngine.Quaternion.Inverse(joint.connectedBody.rotation) * joint.transform.rotation;
        if (king != null && mode == "drop")
            king.GetComponent<UnityEngine.Rigidbody>().AddTorque(king.transform.up * 5, UnityEngine.ForceMode.VelocityChange);
        int contacts = 0;
        var contact = tire.GetComponent<BrickShift.TireContact>();
        float peakSpin = 0, hubError = 0;
        var body = joint.GetComponent<UnityEngine.Rigidbody>();
        float finalError = 0;
        float error = 0, tilt = 0, ground = 0, last = 0, kingTilt = 0, maxKing = 0;
        var shape = views[axle + 1].GetComponent<UnityEngine.Collider>();
        var opposite = views[axle + 2].GetComponentInParent<BrickShift.TireContact>();
        int otherTouches = 0;
        for (int i = 0; i < 160; i++)
        {
            vehicle.ApplyInput(.1f, -1, false);
            physics.Simulate(dt);
            var host = joint.connectedBody;
            var expected = host.position + host.rotation * (mount.localPosition + mount.localRotation * local);
            var actual = body.position + body.rotation * joint.anchor;
            finalError = (expected-actual).magnitude;
            error = UnityEngine.Mathf.Max(error, finalError);
            if (contact.Touching) contacts++;
            if (opposite.Touching) otherTouches++;
            peakSpin = UnityEngine.Mathf.Max(peakSpin, UnityEngine.Mathf.Abs(UnityEngine.Vector3.Dot(
                tire.angularVelocity - spin.connectedBody.angularVelocity, tire.rotation * UnityEngine.Vector3.right)));
            var separation = tire.position + tire.rotation * spin.anchor -
                (spin.connectedBody.position + spin.connectedBody.rotation * spin.connectedAnchor);
            hubError = UnityEngine.Mathf.Max(hubError, separation.magnitude);
            if (king != null)
                yawTravel = UnityEngine.Mathf.Max(yawTravel, UnityEngine.Quaternion.Angle(initialYaw,
                    UnityEngine.Quaternion.Inverse(host.rotation) * body.rotation));
            var fixedFrame = host.rotation * mount.localRotation;
            var axis = (king != null ? body.rotation : fixedFrame) * UnityEngine.Vector3.right;
            last = UnityEngine.Vector3.Angle(axis, tire.rotation * UnityEngine.Vector3.right);
            kingTilt = king == null ? 0 : UnityEngine.Vector3.Angle(fixedFrame * UnityEngine.Vector3.up, body.rotation * UnityEngine.Vector3.up);
            maxKing = UnityEngine.Mathf.Max(maxKing, kingTilt);
            tilt = UnityEngine.Mathf.Max(tilt, last);
            if (UnityEngine.Physics.ComputePenetration(shape, tire.position, tire.rotation,
                floor, floor.transform.position, floor.transform.rotation, out var direction, out float depth))
                ground = UnityEngine.Mathf.Max(ground,depth);
        }
        bool driveOff = king == null || king.angularYZDrive.maximumForce == 0;
        bool freeSteering = king == null || mode != "drop" ||
            (yawTravel > 1 && king.angularYMotion == UnityEngine.ConfigurableJointMotion.Limited &&
            king.angularXMotion == UnityEngine.ConfigurableJointMotion.Locked &&
            king.angularZMotion == UnityEngine.ConfigurableJointMotion.Locked);
        bool pass = freeSteering && split == (force >= 70 || mode == "repeat") && (split || force == 0 || angle > 0) &&
            (split || contacts + otherTouches > 0) && (mode != "drop" || contacts > 0) &&
            (!split || (driveOff && jump < .1f && hubError < .01f &&
            tilt < 1.1f && maxKing < 1.1f)) && last < 1 && kingTilt < 1 && finalError < .01f &&
            ground < .06f && peakSpin > 0;
        rows.Add(new { axle, mode, force, pass, angle, split, jump, yawTravel, contacts, otherTouches, hubError, peakSpin,
            tilt, last, maxKing, kingTilt, error, finalError, ground, driveOff });
    }
    finally { UnityEngine.Object.DestroyImmediate(root); }
}
