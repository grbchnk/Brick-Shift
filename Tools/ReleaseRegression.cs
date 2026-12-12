// Play Mode. Validate all three stud release modes against an ordinary connected obstacle.
var game = UnityEngine.Object.FindAnyObjectByType<BrickShift.BrickShiftGame>();
if (!UnityEngine.Application.isPlaying || game == null) throw new System.InvalidOperationException("Enter Play Mode.");
var type = game.GetType();
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var prefs = type.Assembly.GetType("BrickShift.GamePreferences")
    .GetProperty("Current", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
var output = System.IO.Path.GetFullPath("Logs/ReleaseRegression.txt");
game.StartCoroutine(Run());
return output;

System.Collections.IEnumerator Run()
{
    var names = new[] { "DrivingPhysicsStepIndex", "GameSpeed", "ModelSize", "Gravity", "ImpactSlowMotion",
        "ConnectedTrackStructures", "DebrisSleep", "StudRelease" };
    var values = new object[] { 4, 1f, 1f, 9.81f, false, true, 1 };
    var saved = new object[names.Length];
    var mode = prefs.GetType().GetField("StudRelease");
    var results = new System.Collections.Generic.List<string>();
    var step = new UnityEngine.WaitForFixedUpdate();
    try
    {
        game.ReturnToBench();
        for (int i = 0; i < names.Length; i++)
        {
            var field = prefs.GetType().GetField(names[i]);
            saved[i] = field.GetValue(prefs);
            if (i < values.Length) field.SetValue(prefs, values[i]);
        }
        foreach (var release in System.Enum.GetValues(mode.FieldType))
        {
            mode.SetValue(prefs, release);
            game.StartRun();
            var props = (UnityEngine.Transform)type.GetField("looseParts", flags).GetValue(game);
            var wall = props.Find("Staggered wall");
            var section = wall.GetComponent<BrickShift.TestVehicle>();
            var broken = (System.Collections.ICollection)section.GetType().GetProperty("BrokenMounts", flags).GetValue(section);
            for (int i = 0; i < 80; i++) yield return step;
            bool intact = section.Body.IsSleeping() && broken.Count == 0;
            float mass = section.Body.mass;
            int shapes = wall.GetComponentsInChildren<UnityEngine.Collider>().Length;
            var ball = new UnityEngine.GameObject("Impact", typeof(UnityEngine.SphereCollider), typeof(UnityEngine.Rigidbody));
            ball.transform.SetParent(props, false);
            ball.transform.position = wall.position + UnityEngine.Vector3.up * 2 - wall.forward * 3;
            ball.GetComponent<UnityEngine.SphereCollider>().radius = .65f;
            var body = ball.GetComponent<UnityEngine.Rigidbody>();
            body.mass = 4;
            body.useGravity = false;
            body.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
            body.linearVelocity = wall.forward * 100;
            UnityEngine.Object.Destroy(ball, .3f);
            for (int i = 0; i < 200; i++) yield return step;
            // A damaged seam can still have an alternate load path. Exercise repeated loads
            // on a corner brick as well as the single central collision.
            int collisionFailures = broken.Count;
            var strike = section.GetType().GetMethod("Strike", flags);
            for (int i = 0; i < 12; i++)
            {
                if (wall.GetComponentsInChildren<UnityEngine.Rigidbody>().Length > 1) break;
                strike.Invoke(section, new object[] { 58, UnityEngine.Vector3.zero, UnityEngine.Vector3.forward, 25f });
                yield return step;
            }
            float total = 0;
            bool valid = true;
            var fragments = wall.GetComponentsInChildren<UnityEngine.Rigidbody>();
            foreach (var fragment in fragments)
            {
                total += fragment.mass;
                valid &= fragment.detectCollisions && !fragment.isKinematic && float.IsFinite(fragment.position.sqrMagnitude)
                    && float.IsFinite(fragment.angularVelocity.sqrMagnitude) && float.IsFinite(fragment.linearVelocity.sqrMagnitude);
            }
            int remaining = wall.GetComponentsInChildren<UnityEngine.Collider>().Length;
            bool pass = valid && intact && collisionFailures > 0 && fragments.Length > 1 && remaining == shapes &&
                UnityEngine.Mathf.Abs(total - mass) < .00001f;
            results.Add(System.FormattableString.Invariant(
                $"{(pass ? "PASS" : "FAIL")} {release} intact={intact} fragments={fragments.Length} initial={collisionFailures} broken={broken.Count} shapes={remaining}/{shapes} mass={total:F7}/{mass:F7}"));
            game.ReturnToBench();
            yield return null;
        }
    }
    finally
    {
        game.ReturnToBench();
        for (int i = 0; i < names.Length; i++)
            if (saved[i] != null) prefs.GetType().GetField(names[i]).SetValue(prefs, saved[i]);
        System.IO.File.WriteAllLines(output, results);
    }
}
