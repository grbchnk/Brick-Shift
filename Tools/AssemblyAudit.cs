// Repeatable geometry and editor placement probe. Run via Invoke-VehiclePhysicsAudit.ps1.
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
var stacks = typeof(BrickShift.BrickShiftGame).GetMethod("StackPieces", flags);
var collect = typeof(BrickShift.VehicleAssembly).GetMethod("ConnectedAssemblies", flags);
var results = new System.Collections.Generic.List<object>();
foreach (var shape in new[] { (36,16,1,false), (8,15,3,false), (16,8,4,true), (64,24,2,false) })
{
    var parts = new System.Collections.Generic.List<BrickShift.VehiclePart>(
        (System.Collections.Generic.IEnumerable<BrickShift.VehiclePart>)stacks.Invoke(null,
            new object[] { shape.Item1, shape.Item2, shape.Item3, shape.Item4, true }));
    var args = new object[] { parts };
    var groups = (BrickShift.VehicleAssembly[])collect.Invoke(null, args);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    const int iterations = 5;
    for (int i = 0; i < iterations; i++) groups = (BrickShift.VehicleAssembly[])collect.Invoke(null, args);
    double build = watch.Elapsed.TotalMilliseconds / iterations;
    var signature = new System.Text.StringBuilder();
    int links = 0;
    foreach (var group in groups)
    {
        signature.Append('|');
        foreach (var p in group.Parts) signature.Append(p.Id).Append(',');
        foreach (var link in group.Connections)
        {
            signature.Append($" {link.PartA},{link.MountA},{link.PartB},{link.MountB}");
            links++;
        }
    }
    var assembly = groups[0];
    var held = assembly.NewPart(BrickShift.PartKind.Beam);
    int candidates = 0, accepted = 0;
    watch.Restart();
    for (int k = assembly.Parts.Count - 1; k >= System.Math.Max(0,assembly.Parts.Count - 12); k--)
    {
        var p = assembly.Parts[k];
        for (int m = 0; m < p.Spec.Mounts.Count; m++)
        foreach (var pose in assembly.SnapsAt(held, 0, p.Id, m, p.WorldMount(m)))
        {
            candidates++;
            bool valid = assembly.CanPlace(pose);
            if (valid) accepted++;
            signature.Append(pose.Position.ToString("F5")).Append(pose.Rotation.ToString("F5")).Append(valid);
        }
    }
    double placement = watch.Elapsed.TotalMilliseconds;
    // Compare the preview path to an actual edit on a copy, outside the timed interval.
    int probes = 0;
    void Check(BrickShift.VehiclePart pose)
    {
        probes++;
        if (assembly.CanPlace(pose) != assembly.Copy().Place(pose))
            throw new System.InvalidOperationException($"Placement mismatch at {pose.Position}");
    }
    Check(assembly.Parts[0]);
    Check(held.At(UnityEngine.Vector3.up * 100, UnityEngine.Quaternion.identity));
    for (int k = 0; k < assembly.Parts.Count; k += System.Math.Max(1, assembly.Parts.Count / 8))
    {
        var target = assembly.Parts[k];
        Check(held.At(target.Position, target.Rotation));
        for (int m = 0; m < target.Spec.Mounts.Count; m++)
        foreach (var pose in assembly.SnapsAt(held, 1, target.Id, m, target.WorldMount(m)))
            Check(pose);
    }
    using var sha = System.Security.Cryptography.SHA256.Create();
    string hash = System.Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(signature.ToString())));
    results.Add(new { count = parts.Count, sections = groups.Length, links, candidates, accepted, hash, build, placement, probes });
}
return results;
