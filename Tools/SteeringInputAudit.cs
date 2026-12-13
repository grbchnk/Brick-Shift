// Run with Invoke-VehiclePhysicsAudit.ps1 -AuditScript SteeringInputAudit.cs.
// Exercise the same post-deadzone stick values and fixed-step key filter as FixedUpdate.
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var rows = new System.Collections.Generic.List<object>();
var vehicle = typeof(BrickShift.TestVehicle);
var prefs = vehicle.Assembly.GetType("BrickShift.GamePreferences");
var settings = prefs.GetProperty("Current", flags).GetValue(null);
var smooth = prefs.GetField("ProgressiveStick", flags);
var sensitivity = prefs.GetField("SteeringSensitivity", flags);
var originalCurve = smooth.GetValue(settings);
var originalGain = sensitivity.GetValue(settings);
var stick = (System.Func<float, float>)prefs.GetMethod("Steering", flags).CreateDelegate(typeof(System.Func<float, float>));
try
{
    foreach (bool progressive in new[] {true, false})
    foreach (float gain in new[] {.5f, 1f, 2f})
    {
        smooth.SetValue(settings, progressive);
        sensitivity.SetValue(settings, gain);
        bool pass = stick(0) == 0 && stick(1) == 1 && stick(-1) == -1 && stick(1.01f) == 1;
        for (int i = 1; i <= 100; i++)
        {
            float x = i / 100f;
            pass &= stick(x) >= stick((i - 1) / 100f) && stick(x) == -stick(-x);
        }
        float half = stick(.5f);
        if (gain == 1) pass &= UnityEngine.Mathf.Approximately(half, progressive ? .25f : .5f);
        rows.Add(new { progressive, gain, half, pass });
    }
}
finally
{
    smooth.SetValue(settings, originalCurve);
    sensitivity.SetValue(settings, originalGain);
}
var keyboard = vehicle.GetMethod("KeyboardCommand", flags);
foreach (int steps in new[] {20, 40, 80})
{
    float dt = .2f / steps;
    object[] inputs = {0f, 1f, dt};
    float Key(float x)
    {
        inputs[1] = x;
        return (float)keyboard.Invoke(null, inputs);
    }
    float half = 0, full = 0;
    for (int i = 1; i <= steps; i++)
    {
        full = Key(1);
        if (i == steps / 2) half = full;
    }
    float reverse = Key(-1);
    for (int i = 1; i < steps; i++) Key(-1);
    float release = 0;
    for (int i = 0; i < steps / 2; i++) release = Key(0);
    rows.Add(new { dt, half, full, reverse, release,
        pass = full > .999f && System.Math.Abs(half - .25f) < .001f && reverse < 0 && release == 0 });
}
return rows;
