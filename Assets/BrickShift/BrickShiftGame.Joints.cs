using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        // Keep the assembly immutable during a gesture. Preview transforms use the
        // original pose, so neither repeated drags nor a cancelled edit accumulate drift.
        sealed class JointDrag
        {
            internal VehiclePart Part;
            internal int Segment = -1, Mate;
            internal Vector3 Pivot, Axis, Grab;
            internal Vector2 LastPoint, Limits, Swipe;
            internal float Initial, Delta, Requested, Step = 2;
            internal bool Stepped;
            internal readonly HashSet<(int, int)> Bearings = new();
            internal bool Blocked;
            internal string Label;
            internal readonly HashSet<int> Branch = new();
            internal readonly List<(Transform Node, Vector3 Position, Quaternion Rotation)> Nodes = new();
            internal readonly List<(Collider Shape, Vector3 Position, Quaternion Rotation, Vector3 Center, Vector3 Half)> Shapes = new();
            internal readonly HashSet<Collider> Moving = new();
            internal Collider[] Nearby = new Collider[32];
            internal LineRenderer Arc;

            internal void Add(Transform node)
            {
                Nodes.Add((node, node.position, node.rotation));
                foreach (Collider shape in node.GetComponentsInChildren<Collider>())
                {
                    Transform t = shape.transform;
                    Bounds bounds = shape.bounds;
                    Shapes.Add((shape, t.position, t.rotation, bounds.center, bounds.extents));
                    Moving.Add(shape);
                    float radius = Vector3.ProjectOnPlane(bounds.center - Pivot, Axis).magnitude + bounds.extents.magnitude;
                    Step = Mathf.Min(Step, Mathf.Max(.12f, 2 * Mathf.Rad2Deg * PartSpec.Millimeter / Mathf.Max(.01f, radius)));
                }
            }

            internal Vector3 Turn(Vector3 p, Quaternion q) => Pivot + q * (p - Pivot);
        }

        JointDrag jointDrag;
        RaycastHit pressedJointHit;

        internal static bool CanPose(PartSpec spec)
        {
            if (spec.Articulation != null || spec.PivotDoor || spec.RotaryJoint != null) return true;
            foreach (Mount m in spec.Mounts)
                if (m.IsClip || m.Kind == MountKind.Insert && m.Key?.StartsWith("fingers:") == true) return true;
            return false;
        }

        bool StartJointDrag()
        {
            if (Keyboard.current?.altKey.isPressed == true || pressedJointHit.collider == null ||
                !pickIds.TryGetValue(pressedJointHit.collider, out int id) || id != pressedPartId ||
                (selectionIds.Count > 1 && selectionIds.Contains(id))) return false;
            VehiclePart part = assembly.Find(id);
            if (part == null || part.GroupId != null || !CanPose(part.Spec)) return false;
            Transform root = partViews[id];
            PartSpec spec = part.Spec;
            var drag = new JointDrag { Part = part, Label = spec.Name, LastPoint = workshopPressPoint };
            if (spec.Articulation is ArticulatedSpec rig)
            {
                Transform node = pressedJointHit.collider.transform;
                while (node != root && node.parent != root) node = node.parent;
                if (node == root) return false;
                int index = node.GetSiblingIndex();
                while (index > 0 && rig.segments[index].limits == Vector2.zero)
                    index = rig.segments[index].parent;
                if (index <= 0) return false;
                var entry = rig.segments[index];
                node = root.GetChild(index);
                // Recover the joint frame from the posed node, including parent turns.
                drag.Pivot = node.TransformPoint(Quaternion.Inverse(entry.Orientation) * (entry.pivot - entry.position));
                drag.Axis = node.TransformVector(Quaternion.Inverse(entry.Orientation) * entry.axis).normalized;
                drag.Label = entry.name;
                drag.Segment = index;
                for (int j = index; j < rig.segments.Length; j++)
                    if (rig.InBranch(j, index)) drag.Add(root.GetChild(j));
            }
            else if (spec.PivotDoor)
            {
                drag.Pivot = root.TransformPoint(spec.Mounts[0].Position);
                drag.Axis = root.up;
                drag.Segment = 0;
                drag.Add(root.GetChild(0));
            }
            else if (!PrepareRotaryBranch(drag))
            {
                return false;
            }

            if (drag.Blocked)
            {
                hud.SetStatus("Поворот заблокирован дополнительным креплением", true);
                return true;
            }
            if (drag.Segment >= 0)
            {
                drag.Initial = part.Angle(drag.Segment);
                drag.Limits = spec.WorkshopLimits(drag.Segment);
                if (part.Mirrored) drag.Axis = -drag.Axis;
            }
            if (spec.Turntable || drag.Segment < 0) drag.Limits = new Vector2(-360, 360);
            drag.Requested = drag.Initial;
            drag.Grab = Vector3.ProjectOnPlane(pressedJointHit.point - drag.Pivot, drag.Axis);
            drag.Pivot = pressedJointHit.point - drag.Grab;
            if (drag.Grab.sqrMagnitude < .0004f)
                drag.Grab = Vector3.Cross(drag.Axis, view.transform.forward).normalized * .25f;
            if (drag.Grab.sqrMagnitude < .0004f) drag.Grab = view.transform.right * .25f;
            // Edge-on hinges have two points with zero projected velocity. Keep a
            // stable screen direction there so a drag can pass through the dead spot.
            Vector3 eye = (view.transform.position - drag.Pivot).normalized;
            if (Mathf.Abs(Vector3.Dot(eye, drag.Axis)) < .32f)
            {
                Vector3 tangent = Vector3.Cross(drag.Axis, drag.Grab);
                Vector2 projected = view.WorldToScreenPoint(pressedJointHit.point + tangent) -
                    view.WorldToScreenPoint(pressedJointHit.point);
                if (projected.magnitude < 8)
                {
                    Vector3 side = Vector3.Cross(drag.Axis, eye);
                    projected = view.WorldToScreenPoint(drag.Pivot + side) - view.WorldToScreenPoint(drag.Pivot);
                }
                drag.Swipe = projected.normalized * Mathf.Clamp(projected.magnitude, 75, 225);
            }
            hud.HoverWorkshopPart(null, default);
            jointDrag = drag;
            if (selection != null) selection.gameObject.SetActive(false);
            drag.Arc = art.JointArc(bench);
            return true;
        }

        bool PrepareRotaryBranch(JointDrag drag)
        {
            VehiclePart part = drag.Part;
            int id = part.Id;
            bool table = part.Spec.Turntable;
            var members = new Dictionary<int, VehiclePart>();
            foreach (VehiclePart member in assembly.Parts) members.Add(member.Id, member);
            var edges = new Dictionary<int, List<int>>();
            var queue = new Queue<int>();
            void Visit(int next)
            {
                if (drag.Branch.Add(next)) queue.Enqueue(next);
            }
            void Link(int from, int to)
            {
                if (!edges.TryGetValue(from, out var list)) edges[from] = list = new List<int>();
                list.Add(to);
            }

            // Choose the nearest engaged pivot when a part has several bars.
            float nearest = float.PositiveInfinity;
            foreach (PartConnection link in assembly.Connections)
            {
                if (table) break;
                if (!link.Touches(id)) continue;
                bool first = link.PartA == id;
                Mount mount = part.WorldMount(first ? link.MountA : link.MountB);
                if (!mount.HasPivot && !(mount.Kind == MountKind.Insert && mount.Key?.StartsWith("fingers:") == true))
                    continue;
                float distance = (pressedJointHit.point - mount.Position).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                drag.Mate = first ? link.PartB : link.PartA;
                drag.Pivot = mount.Position;
                drag.Axis = mount.Guide == Vector3.zero ? mount.Normal : mount.Guide;
                Mount mate = members[drag.Mate].WorldMount(first ? link.MountB : link.MountA);
                drag.Initial = mount.HasPivot ? Vector3.SignedAngle(-mate.Normal, mount.Normal, drag.Axis) : 0;
            }
            if (!table && drag.Mate == 0) return false;

            // Cut coaxial bearings together. A second path back to the fixed side
            // forms a rigid loop and must never be torn apart by a workshop gesture.
            foreach (PartConnection link in assembly.Connections)
            {
                if (link.Touches(id))
                {
                    bool a = link.PartA == id;
                    int other = a ? link.PartB : link.PartA;
                    Mount mount = part.WorldMount(a ? link.MountA : link.MountB);
                    if (table && mount.Kind == MountKind.Stud)
                    {
                        Visit(other);
                        continue;
                    }
                }
                if (!table)
                {
                    Mount pivot = members[link.PartA].WorldMount(link.MountA);
                    if ((pivot.HasPivot || pivot.Key?.StartsWith("fingers:") == true) &&
                        Mathf.Abs(Vector3.Dot(pivot.HasPivot ? pivot.Guide : pivot.Normal, drag.Axis)) > .9999f &&
                        Vector3.ProjectOnPlane(pivot.Position - drag.Pivot, drag.Axis).sqrMagnitude < .000004f)
                    {
                        drag.Bearings.Add((link.PartA, link.PartB));
                        drag.Bearings.Add((link.PartB, link.PartA));
                        continue;
                    }
                }
                Link(link.PartA, link.PartB);
                Link(link.PartB, link.PartA);
            }
            if (table)
            {
                drag.Segment = 0;
                drag.Pivot = part.WorldPoint(part.Spec.RotaryJoint.pivot);
                drag.Axis = part.Rotation * part.LocalVector(part.Spec.RotaryJoint.axis);
                drag.Add(partViews[id].GetChild(0));
            }
            else
            {
                Visit(id);
            }
            while (queue.Count > 0)
                if (edges.TryGetValue(queue.Dequeue(), out var neighbors))
                    foreach (int next in neighbors) Visit(next);

            drag.Blocked = drag.Branch.Contains(table ? id : drag.Mate);
            if (drag.Blocked) return true;
            if (!table && drag.Branch.Contains(assembly.Parts[0].Id))
            {
                // Dragging the fixed half should still operate the movable half.
                drag.Branch.Clear();
                Visit(drag.Mate);
                while (queue.Count > 0)
                    if (edges.TryGetValue(queue.Dequeue(), out var adjacent))
                        foreach (int next in adjacent) Visit(next);
                drag.Part = assembly.Find(drag.Mate);
                drag.Mate = id;
                drag.Initial = -drag.Initial;
                drag.Label = drag.Part.Spec.Name;
            }
            foreach (int moving in drag.Branch) drag.Add(partViews[moving]);
            return true;
        }

        static bool FootClearance(JointDrag drag, Collider other, float depth)
        {
            // The picking boxes fill the sole recess and the gaps between studs.
            // Limit the allowance to legs on the support plane, never a wall or backrest.
            var spec = drag.Part.Spec;
            if (spec.Category != PartCategory.Figures || drag.Segment <= 0 ||
                other is not BoxCollider box) return false;
            var segments = spec.Articulation.segments;
            int parent = segments[drag.Segment].parent;
            if (parent <= 0 || segments[parent].limits != Vector2.zero) return false;
            Vector3 up = drag.Part.Rotation * Vector3.up;
            Transform t = box.transform;
            Vector3 local = t.InverseTransformDirection(up);
            Vector3 extent = Vector3.Scale(box.size, t.lossyScale) * .5f;
            float top = Vector3.Dot(t.TransformPoint(box.center) - drag.Part.Position, up) +
                Mathf.Abs(local.x * extent.x) + Mathf.Abs(local.y * extent.y) + Mathf.Abs(local.z * extent.z);
            return top <= PartSpec.StudHeight + .002f && depth <= Mathf.Max(0, top) + .025f;
        }

        static bool DoorStudClearance(JointDrag drag, BoxCollider stud, Collider leaf,
            Vector3 position, Quaternion rotation, float depth)
        {
            // Picking boxes square off round studs and fill the recess in the hinge.
            // Limit the exception to studs on the mounting plane, not the plate body.
            Vector3 center = stud.transform.TransformPoint(stud.center);
            foreach (Mount mount in drag.Part.Spec.Mounts)
            {
                if (mount.Kind != MountKind.Socket) continue;
                Vector3 normal = drag.Part.Rotation * drag.Part.LocalVector(mount.Normal);
                Vector3 expected = drag.Part.WorldPoint(mount.Position) - normal * (PartSpec.StudHeight * .5f);
                if (Mathf.Abs(Vector3.Dot(center - expected, normal)) > .002f) continue;
                Vector3 local = stud.transform.InverseTransformDirection(normal);
                Vector3 size = Vector3.one * PartSpec.StudDiameter +
                    new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z)) *
                    (PartSpec.StudHeight - PartSpec.StudDiameter);
                if ((stud.size - size).sqrMagnitude > .000004f) continue;
                if ((center - expected).sqrMagnitude <= .000004f) return true;

                // The lower edge may brush a neighbouring stud when fully closed.
                // Allow only the overlap already present in the original closed pose.
                Quaternion close = Quaternion.AngleAxis(-drag.Initial, drag.Axis);
                return Physics.ComputePenetration(leaf, drag.Turn(position, close), close * rotation,
                    stud, stud.transform.position, stud.transform.rotation, out _, out float closedDepth) &&
                    depth <= closedDepth + .002f;
            }
            return false;
        }

        bool HitsObstacle(JointDrag drag, float angle)
        {
            Quaternion turn = Quaternion.AngleAxis(angle, drag.Axis);
            foreach (var shape in drag.Shapes)
            {
                Vector3 center = drag.Turn(shape.Center, turn);
                int count;
                while ((count = Physics.OverlapBoxNonAlloc(center, shape.Half, drag.Nearby, turn,
                    Physics.AllLayers, QueryTriggerInteraction.Ignore)) == drag.Nearby.Length)
                    System.Array.Resize(ref drag.Nearby, drag.Nearby.Length * 2);
                for (int i = 0; i < count; i++)
                {
                    Collider other = drag.Nearby[i];
                    if (!pickIds.TryGetValue(other, out int id) || drag.Moving.Contains(other)) continue;
                    // The pin and the socket, and the segments of a rig, overlap by design.
                    if (drag.Segment >= 0 && id == drag.Part.Id && pickIds[shape.Shape] == id) continue;
                    Transform obstacle = other.transform;
                    if (!Physics.ComputePenetration(shape.Shape, drag.Turn(shape.Position, turn), turn * shape.Rotation,
                        other, obstacle.position, obstacle.rotation, out _, out float depth) || depth <= .002f) continue;
                    if (drag.Segment == 0 && !drag.Part.Spec.Turntable && other is BoxCollider stud &&
                        DoorStudClearance(drag, stud, shape.Shape, shape.Position, shape.Rotation, depth)) continue;
                    if (FootClearance(drag, other, depth)) continue;
                    if (drag.Bearings.Contains((id, pickIds[shape.Shape])) &&
                        Vector3.ProjectOnPlane(shape.Center - drag.Pivot, drag.Axis).magnitude <=
                        shape.Half.magnitude + PartSpec.Stud * .45f) continue;
                    // Existing insertion clearances can be negative in coarse CAD
                    // colliders. Permit separation, but never deepen that overlap.
                    if (Physics.ComputePenetration(shape.Shape, shape.Position, shape.Rotation, other,
                        obstacle.position, obstacle.rotation, out _, out float original) && depth <= original + .002f) continue;
                    return true;
                }
            }
            return false;
        }

        void UpdateJointDrag(Vector2 point, bool released, bool cancel)
        {
            JointDrag drag = jointDrag;
            if (cancel)
            {
                jointDrag = null;
                Discard(drag.Arc.transform);
                foreach (var node in drag.Nodes)
                    node.Node.SetPositionAndRotation(node.Position, node.Rotation);
                RefreshBuildPose();
                return;
            }
            Vector3 radial = Quaternion.AngleAxis(drag.Delta, drag.Axis) * drag.Grab;
            Vector3 tangent = Vector3.Cross(drag.Axis, radial);
            Vector2 direction = view.WorldToScreenPoint(drag.Pivot + radial + tangent) -
                view.WorldToScreenPoint(drag.Pivot + radial);
            if (drag.Swipe != Vector2.zero) direction = drag.Swipe;
            float pixels = direction.magnitude;
            if (pixels < 5) direction = Vector2.right;
            float change = Vector2.Dot(point - drag.LastPoint, direction.normalized) *
                Mathf.Rad2Deg / Mathf.Clamp(pixels, 65, 260);
            drag.LastPoint = point;
            bool stepped = Keyboard.current?.shiftKey.isPressed == true;
            if (drag.Stepped && !stepped) drag.Requested = drag.Initial + drag.Delta;
            drag.Stepped = stepped;
            drag.Requested = Mathf.Clamp(drag.Requested + change, drag.Limits.x, drag.Limits.y);
            float desired = stepped ? Mathf.Round(drag.Requested / 15f) * 15f : drag.Requested;
            float target = Mathf.Clamp(desired, drag.Limits.x, drag.Limits.y) - drag.Initial;
            if (released && !stepped && Mathf.Abs(target + drag.Initial) < 2) target = -drag.Initial;
            if (released && !stepped && drag.Segment < 0)
            {
                // Return to a grid-aligned pose when closing a two-part hinge.
                var fixedPart = assembly.Find(drag.Mate);
                foreach (PartConnection link in assembly.Connections)
                {
                    if (!link.Touches(drag.Mate) || !link.Touches(drag.Part.Id)) continue;
                    bool first = link.PartA == drag.Mate;
                    Mount anchor = fixedPart.WorldMount(first ? link.MountA : link.MountB);
                    Mount leaf = drag.Part.WorldMount(first ? link.MountB : link.MountA);
                    if (anchor.Guide == Vector3.zero) break;
                    float rest = Vector3.SignedAngle(leaf.Normal, -anchor.Normal, drag.Axis);
                    float correction = Mathf.DeltaAngle(target, rest);
                    if (Mathf.Abs(correction) < 2) target += correction;
                    break;
                }
            }
            float before = drag.Delta;
            if (Mathf.Abs(target - before) > .0001f) drag.Blocked = false;
            while (Mathf.Abs(target - drag.Delta) > .0001f)
            {
                float next = Mathf.MoveTowards(drag.Delta, target, drag.Step);
                if (HitsObstacle(drag, next))
                {
                    drag.Blocked = true;
                    if (stepped) drag.Delta = before;
                    drag.Requested = drag.Initial + drag.Delta;
                    break;
                }
                drag.Delta = next;
            }
            Quaternion turn = Quaternion.AngleAxis(drag.Delta, drag.Axis);
            foreach (var node in drag.Nodes)
                node.Node.SetPositionAndRotation(drag.Turn(node.Position, turn), turn * node.Rotation);
            if (Mathf.Abs(before - drag.Delta) > .0001f) Physics.SyncTransforms();

            float angle = drag.Initial + drag.Delta;
            if (!released)
            {
                DrawJointArc(drag);
                hud.SetStatus($"{drag.Label}   {angle:0}°     " + (drag.Blocked ? "Упор     " : "") +
                    (stepped ? "Шаг 15°" : "Shift — шаг 15°") + "     Отпустите ЛКМ для фиксации     Esc — отменить", drag.Blocked);
                return;
            }
            jointDrag = null;
            Discard(drag.Arc.transform);
            if (Mathf.Abs(drag.Delta) > .001f)
            {
                var changed = new Dictionary<int, VehiclePart>();
                foreach (int id in drag.Branch)
                {
                    VehiclePart original = assembly.Find(id);
                    Transform node = partViews[id];
                    changed.Add(id, original.At(node.localPosition, node.localRotation));
                }
                if (drag.Segment >= 0)
                {
                    float[] angles = drag.Part.JointAngles == null ?
                        new float[drag.Part.Spec.Articulation?.segments.Length ?? 1] :
                        (float[])drag.Part.JointAngles.Clone();
                    angles[drag.Segment] = drag.Part.Spec.Turntable ? Mathf.DeltaAngle(0, angle) :
                        Mathf.Clamp(angle, drag.Limits.x, drag.Limits.y);
                    changed.Add(drag.Part.Id, drag.Part.WithAngles(angles));
                }
                Remember(assembly.Copy());
                assembly.ApplyPose(changed);
            }
            // The picking colliders already follow the preview. Keep the existing
            // model and only refresh bounds, cached actions and snap candidates.
            RefreshBuildPose();
        }

        void DrawJointArc(JointDrag drag)
        {
            float scale = Vector3.Distance(view.transform.position, drag.Pivot) / Mathf.Max(1, view.pixelHeight);
            float radius = Mathf.Max(drag.Grab.magnitude, 42 * scale);
            drag.Arc.widthMultiplier = scale * 2.4f;
            art.TintJointArc(drag.Arc, drag.Blocked);
            for (int i = 0; i < drag.Arc.positionCount; i++)
            {
                float offset = Mathf.Lerp(-32, 32, i / (drag.Arc.positionCount - 1f));
                Vector3 point = drag.Pivot + Quaternion.AngleAxis(drag.Delta + offset, drag.Axis) *
                    (drag.Grab.normalized * radius);
                drag.Arc.SetPosition(i, Vector3.MoveTowards(point, view.transform.position, .04f));
            }
        }
    }
}
