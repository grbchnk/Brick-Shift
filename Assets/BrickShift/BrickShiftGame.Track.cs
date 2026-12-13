using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        Rigidbody[] trackLifts;
        TrackBridge trackBridge;
        readonly Dictionary<(int Studs, int Courses, int Rows, bool Tapered), VehicleAssembly[]> trackAssemblies = new();
        readonly TrackDebrisSleep trackDebrisSleep = new();
        readonly List<TestVehicle> trackSections = new();
        readonly List<TestVehicle.BrokenMount> driveAnalysisMounts = new();
        readonly List<TestVehicle.RecoveringMount> driveRecoveringMounts = new();
        bool driveAnalysis;
        Vector3? driveImpactPoint, driveImpactTail;
        double driveImpactStep;
        float driveImpactImpulse;
        int driveImpactPart;
        readonly TrackLiftMotion[] liftMotions = new TrackLiftMotion[WorkshopArt.LiftCenters.Length];

        struct TrackLiftMotion
        {
            public float Height, Target, Speed, Dwell;
        }

        void ClearDriveAnalysis(bool clearTrack = true)
        {
            if (clearTrack) trackSections.Clear();
            driveAnalysisMounts.Clear();
            driveRecoveringMounts.Clear();
            driveImpactPoint = driveImpactTail = null;
            driveImpactStep = double.NegativeInfinity;
            driveImpactImpulse = 0;
            driveImpactPart = 0;
        }

        void RestartRunHere()
        {
            Vector3 center = runner.FollowCenter;
            RaycastHit support = default;
            float distance = float.PositiveInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(center, Vector3.down, Mathf.Infinity,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= distance || hit.normal.y < .5f ||
                    !hit.collider.transform.IsChildOf(track) ||
                    !hit.collider.TryGetComponent<TrackSurfaceTag>(out _)) continue;
                support = hit;
                distance = hit.distance;
            }
            if (support.collider == null) return;

            Vector3 heading = Vector3.ProjectOnPlane(runner.Body.rotation * Vector3.forward, Vector3.up);
            if (runner.ChaseTargetIsWheel || heading.sqrMagnitude < .01f)
                heading = WorkshopArt.TrackStartRotation * Vector3.forward;
            Quaternion orientation = Quaternion.LookRotation(Vector3.ProjectOnPlane(heading, support.normal),
                support.normal);
            ResetImpactSequence();
            impactPlayback?.Dispose();
            impactPlayback = null;
            ClearDriveAnalysis(clearTrack: false);
            Discard(runner.transform);
            SpawnVehicle(support.point, orientation, support.normal);
        }

        internal bool DriveAnalysis => driveAnalysis;

        internal void ToggleDriveAnalysis()
        {
            if (runner == null || StrengthMode || RampMode || optionsOpen) return;
            driveAnalysis = !driveAnalysis;
            hud.SetDriveAnalysis(available: true, visible: driveAnalysis);
        }

        void RecordDriveImpact(Collision collision)
        {
            if (collision.collider == null || collision.collider.transform.IsChildOf(runner.transform)) return;
            Vector3 relativeVelocity = collision.relativeVelocity;
            SimulationScale scale = SimulationScale.Active;
            float minimumSpeed = .32f * PartSpec.UnitsPerMeter / scale.TimeFactor;
            if (relativeVelocity.sqrMagnitude < minimumSpeed * minimumSpeed) return;

            double step = Time.fixedTimeAsDouble;
            float minimumImpulse = .012f * scale.MassFactor;
            float strongest = step == driveImpactStep ? driveImpactImpulse : minimumImpulse;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                float impulse = Mathf.Abs(Vector3.Dot(contact.impulse, contact.normal));
                if (impulse <= strongest ||
                    Mathf.Abs(Vector3.Dot(relativeVelocity, contact.normal)) < minimumSpeed) continue;

                strongest = driveImpactImpulse = impulse;
                driveImpactStep = step;
                driveImpactPoint = contact.point;
                driveImpactTail = contact.point + contact.normal * Mathf.Clamp(runner.CameraDistance * .15f, .6f, 4);
                driveImpactPart = runner.ImpactPartId(contact.thisCollider);
            }
        }

        void UpdateDriveAnalysis()
        {
            if (!driveAnalysis || optionsOpen) return;
            driveAnalysisMounts.Clear();
            driveRecoveringMounts.Clear();
            double time = Time.timeAsDouble;
            driveAnalysisMounts.AddRange(runner.BrokenMounts);
            runner.CollectRecoveringMounts(driveRecoveringMounts, time);
            int vehicleCount = driveAnalysisMounts.Count;
            foreach (TestVehicle section in trackSections)
            {
                if (section == null) continue;
                if (section.BrokenMounts.Count > 0) driveAnalysisMounts.AddRange(section.BrokenMounts);
                section.CollectRecoveringMounts(driveRecoveringMounts, time);
            }
            hud.DrawDriveAnalysis(view, driveAnalysisMounts, driveRecoveringMounts, vehicleCount,
                driveImpactPoint, driveImpactTail, driveImpactPart);
        }

        void SpawnTrackDebris()
        {
            PartKind[] parts =
            {
                PartKind.Brick, PartKind.Beam, PartKind.Brick22, PartKind.Plate12,
                PartKind.Plate24, PartKind.Round, PartKind.RoundPlate22, PartKind.Slope12, PartKind.Tile22
            };
            PartPaint[] colors =
            {
                PartPaint.Orange, PartPaint.Mint, PartPaint.Yellow, PartPaint.Cyan, PartPaint.Red,
                PartPaint.White, PartPaint.Navy, PartPaint.Purple
            };
            const int rows = 11, columns = 12;
            var lakeBricks = new Rigidbody[rows * columns];
            var random = new System.Random(6181);
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
            {
                Vector3 point = WorkshopArt.BrickLake + new Vector3(-13.5f + col * 2.4f, .029f, -15.5f + row * 3);
                point += new Vector3((float)random.NextDouble() * .85f, 0, (float)random.NextDouble() * 1.5f);
                Quaternion rotation = Quaternion.Euler(0, random.Next(360), 0);
                lakeBricks[row * columns + col] =
                    LooseBrick(parts[random.Next(parts.Length)], point, rotation, colors[random.Next(colors.Length)]);
                Rigidbody brick = lakeBricks[row * columns + col];
                trackDebrisSleep.Add(brick, brick.GetComponent<BoxCollider>());
            }
            RestLakeBricks(lakeBricks);

            BreakableStack("Crash jump wall", WorkshopArt.CrashWall, 36, 16, 1, connected: true);
            BreakableStack("Staggered wall", new Vector3(-218, 0, 187), 24, 9, 1, yaw: 24);
            BreakableStack("Tall tower", new Vector3(-275, 0, 194), 8, 15, 3);
            BreakableStack("Pyramid", new Vector3(-301, 0, 154), 16, 8, 4, tapered: true);
            BreakableStack("Terraced block", new Vector3(-288, 0, 116), 12, 6, 3, tapered: true, yaw: 45);
            for (int i = 0; i < 5; i++)
                BreakableStack("Brick column", new Vector3(-281 + i * 12, 0, 225 + i % 2 * 8), 4, 7 + i, 1);

            BreakableStack("Upper crash wall", new Vector3(80, WorkshopArt.TrackTopHeight, -225), 20, 7, 1);
            PushBlock(new Vector3(-205, 0, 117), 4, 17);
            PushBlock(new Vector3(-223, 0, 130), 6, 51);
            art.SlalomCones(looseParts);
        }

        static void RestLakeBricks(Rigidbody[] bricks)
        {
            // These pieces are placed loose on a known flat floor. Put separated
            // pieces to sleep at rest and let PhysX wake them on impact.
            Physics.SyncTransforms();
            var bounds = new Bounds[bricks.Length];
            var overlaps = new bool[bricks.Length];
            for (int i = 0; i < bricks.Length; i++)
            {
                Collider[] colliders = bricks[i].GetComponentsInChildren<Collider>();
                bounds[i] = colliders[0].bounds;
                for (int j = 1; j < colliders.Length; j++) bounds[i].Encapsulate(colliders[j].bounds);
                for (int j = 0; j < i; j++)
                {
                    if (bounds[i].min.x > bounds[j].max.x || bounds[j].min.x > bounds[i].max.x ||
                        bounds[i].min.z > bounds[j].max.z || bounds[j].min.z > bounds[i].max.z) continue;
                    overlaps[i] = overlaps[j] = true;
                }
            }

            for (int i = 0; i < bricks.Length; i++)
            {
                if (overlaps[i]) continue;
                bricks[i].position += Vector3.up * (WorkshopArt.BrickLake.y - bounds[i].min.y);
                bricks[i].Sleep();
            }
        }

        void BreakableStack(string name, Vector3 position, int studs, int courses, int rows,
            bool tapered = false, float yaw = 0, bool connected = false)
        {
            Transform root = Group(name, looseParts);
            root.localPosition = position;
            root.localRotation = Quaternion.Euler(0, yaw, 0);
            if (connected || GamePreferences.Current.ConnectedTrackStructures)
            {
                var shape = (studs, courses, rows, tapered);
                if (!trackAssemblies.TryGetValue(shape, out VehicleAssembly[] assemblies))
                {
                    assemblies = VehicleAssembly.ConnectedAssemblies(new List<VehiclePart>(
                        StackPieces(studs, courses, rows, tapered, alignRows: true)));
                    trackAssemblies.Add(shape, assemblies);
                }
                // Side-by-side rows may touch but share no occupied studs.
                foreach (VehicleAssembly assembly in assemblies)
                {
                    Transform section = assemblies.Length == 1 ? root : Group("Connected section", root);
                    var connectedSection = section.gameObject.AddComponent<TestVehicle>();
                    connectedSection.IsTrackStructure = true;
                    connectedSection.LocalMasonryFracture = connected;
                    connectedSection.DebrisSleep = trackDebrisSleep;
                    connectedSection.Assemble(assembly, art, controlled: false, orientation: section.rotation);
                    trackSections.Add(connectedSection);
                    Bounds bounds = RotateRampBounds(connectedSection.ChaseBounds, section.rotation);
                    bounds.center += section.position;
                    RegisterImpactTarget(section, null, bounds, assembly.Parts.Count, connectedSection);
                }
                return;
            }

            root.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            var structure = root.gameObject.AddComponent<TrackBreakable>();
            structure.DebrisSleep = trackDebrisSleep;
            foreach (VehiclePart piece in StackPieces(studs, courses, rows, tapered))
                structure.Add(art.TrackBrick(root, piece), piece.Mass);
            RegisterImpactTarget(root, structure, WallBounds(), structure.PieceCount);

            Bounds WallBounds()
            {
                float height = courses * PartSpec.Height;
                Bounds bounds = RotateRampBounds(new Bounds(Vector3.up * (height / 2),
                    new Vector3(studs * PartSpec.Stud, height + PartSpec.StudHeight, rows * PartSpec.Stud)), root.rotation);
                bounds.center += root.position;
                return bounds;
            }
        }

        static IEnumerable<VehiclePart> StackPieces(int studs, int courses, int rows, bool tapered, bool alignRows = false)
        {
            Quaternion brickRotation = Quaternion.Euler(0, 90, 0);
            PartPaint[] paints = { PartPaint.Red, PartPaint.Orange, PartPaint.Yellow, PartPaint.Navy, PartPaint.White };
            int id = 0;
            for (int course = 0; course < courses; course++)
            {
                int width = tapered ? Mathf.Max(4, studs - 2 * course) : studs;
                int depth = tapered ? Mathf.Max(1, rows - course / 2) : rows;
                // Narrowing by one row must leave the remaining rows on the base stud grid.
                float firstRow = alignRows ? (rows - depth) / 2 - (rows - 1) * .5f : -(depth - 1) * .5f;
                for (int row = 0; row < depth; row++)
                for (int col = 0; col < width;)
                {
                    int length = col == 0 && course % 2 == 1 ? 2 : Mathf.Min(4, width - col);
                    PartKind kind = length == 4 ? PartKind.Brick14 : PartKind.Beam;
                    var point = new Vector3((col + length * .5f - width * .5f) * PartSpec.Stud,
                        (course + .5f) * PartSpec.Height + .008f, (firstRow + row) * PartSpec.Stud);
                    PartPaint paint = paints[(row + course / 2 + col / 4) % paints.Length];
                    yield return new VehiclePart(++id, kind, point, brickRotation, WheelRole.Free, paint);
                    col += length;
                }
            }
        }

        void ResetTrackLift()
        {
            for (int i = 0; i < trackLifts.Length; i++)
            {
                liftMotions[i] = default;
                trackLifts[i].position = WorkshopArt.LiftCenters[i];
            }
            trackBridge.ResetSpan();
        }

        bool OnTrackLift(int index, bool boarding)
        {
            Transform chassis = runner.Body.transform;
            Bounds local = runner.ChaseBounds;
            Vector3 center = runner.Body.position + chassis.rotation * local.center - WorkshopArt.LiftCenters[index];
            Vector3 extent = local.extents;
            // Project the whole build onto the two edges so a partially boarded car cannot trigger ascent.
            Vector3 right = chassis.right * extent.x, up = chassis.up * extent.y, forward = chassis.forward * extent.z;
            float x = Mathf.Abs(right.x) + Mathf.Abs(up.x) + Mathf.Abs(forward.x);
            float y = Mathf.Abs(right.y) + Mathf.Abs(up.y) + Mathf.Abs(forward.y);
            float z = Mathf.Abs(right.z) + Mathf.Abs(up.z) + Mathf.Abs(forward.z);
            float foot = center.y - y - liftMotions[index].Height;
            return (boarding ? foot > -.65f && foot < .65f : foot > -2 && foot < 3) &&
                Mathf.Abs(center.x) + (boarding ? x + .24f : -x) < WorkshopArt.LiftHalfWidth &&
                Mathf.Abs(center.z) + (boarding ? z + .24f : -z) < WorkshopArt.LiftHalfLength;
        }

        void TickTrackLift()
        {
            for (int i = 0; i < trackLifts.Length; i++)
            {
                ref TrackLiftMotion lift = ref liftMotions[i];
                float dt = Time.fixedDeltaTime;
                if (lift.Height == lift.Target)
                {
                    Vector3 velocity = runner.Body.linearVelocity;
                    bool slow = velocity.x * velocity.x + velocity.z * velocity.z < 16 * 16;
                    bool boarded = slow && OnTrackLift(i, boarding: true);
                    bool occupied = boarded || OnTrackLift(i, boarding: false);
                    if (lift.Height == 0 && boarded) lift.Target = WorkshopArt.TrackDeckHeight;
                    else if (lift.Height > 0)
                    {
                        lift.Dwell = occupied ? lift.Dwell + (boarded ? dt : 0) : Mathf.Min(lift.Dwell, 0) - dt;
                        if (lift.Dwell < -2.2f) lift.Target = 0;
                        if (lift.Height == WorkshopArt.TrackDeckHeight && boarded && lift.Dwell >= 2.8f)
                            lift.Target = WorkshopArt.TrackTopHeight;
                    }
                    if (lift.Height == lift.Target) continue;
                    lift.Dwell = 0;
                }

                const float acceleration = 30;
                float speed = Mathf.Min(25, Mathf.Sqrt(2 * acceleration * Mathf.Abs(lift.Target - lift.Height)));
                lift.Speed = Mathf.MoveTowards(lift.Speed, speed, acceleration * dt);
                lift.Height = Mathf.MoveTowards(lift.Height, lift.Target, lift.Speed * dt);
                trackLifts[i].MovePosition(WorkshopArt.LiftCenters[i] + Vector3.up * lift.Height);
                if (lift.Height == lift.Target) lift.Speed = 0;
            }
        }

        string lastPad, padHint;
        bool padGamepad;

        void UpdateTrackStatus()
        {
            string message = Gamepad.current != null ?
                    "L2 / R2 — тормоз и газ   ·   ✕ — ручник   ·   □ — восстановить машину на месте   ·   Правый стик — обзор   ·   Options — мастерская" :
                    "WASD — езда   ·   Пробел — ручник   ·   ПКМ — обзор   ·   R — на старт   ·   Esc — мастерская";
            string pad = WorkshopArt.PadAt(runner.Body.worldCenterOfMass);
            if (pad != null)
            {
                bool gamepad = Gamepad.current != null;
                if (lastPad != pad || padGamepad != gamepad)
                {
                    lastPad = pad;
                    padGamepad = gamepad;
                    padHint = pad + (gamepad
                        ? "   ·   L2 / R2 — тормоз и газ   ·   ✕ — ручник   ·   □ — восстановить   ·   Options — мастерская"
                        : "   ·   WASD — езда   ·   Пробел — ручник   ·   R — на старт   ·   Esc — мастерская");
                }
                message = padHint;
            }
            hud.SetStatus(message, false);
        }
    }
}
