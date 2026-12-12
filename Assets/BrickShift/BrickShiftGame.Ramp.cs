using UnityEngine;
using UnityEngine.InputSystem;

namespace BrickShift
{
    internal enum RampWallType { Standard, Thick, Cubes, Solid }

    public sealed partial class BrickShiftGame
    {
        const float RampRadius = 32;
        const float RampEntryAngle = 78;
        const float RampLead = 14;
        const float RampBottomZ = 15;
        const float RampWallZ = 48;
        const int WallStuds = 48;
        const int WallCourses = 9;
        static readonly int RampWallTypeCount = System.Enum.GetValues(typeof(RampWallType)).Length;

        Transform rampCourse, rampWall;
        VehicleAssembly standardRampWall, thickRampWall;
        bool rampReleased, rampOrbitDrag, rampOrbitHeld;
        float rampYaw, rampPitch, rampZoom;
        float shownRampYaw, shownRampPitch, shownRampDistance, rampZoomVelocity;
        Vector3 rampLookCenter, rampLookVelocity;
        Bounds rampCameraCar, rampCameraWall;
        public bool RampMode => rampCourse != null && rampCourse.gameObject.activeSelf;
        internal RampWallType SelectedRampWall { get; private set; }
        internal bool RampReady => RampMode && runner != null && !rampReleased;
        internal bool RampHit { get; private set; }
        internal bool RampHitVisible => RampHit && (!ImpactPlaybackActive || impactPlayback.ContactShown);

        public void StartRamp()
        {
            if (runner != null || !CanTest) return;
            if (rampCourse == null)
            {
                rampCourse = Group("Downhill crash course", transform);
                art.DownhillCourse(rampCourse, RampRadius, RampEntryAngle, RampLead, RampBottomZ, RampWallZ);
            }
            BeginSimulation();
            rampCourse.gameObject.SetActive(true);
            rampOrbitDrag = false;
            Mouse mouse = Mouse.current;
            rampOrbitHeld = mouse != null && (mouse.rightButton.isPressed || mouse.middleButton.isPressed);
            rampYaw = -90;
            rampPitch = 9;
            rampZoom = 1;
            ResetRamp();
            hud.Refresh();
        }

        internal void SelectRampWall(RampWallType type)
        {
            if (!RampMode || SelectedRampWall == type) return;
            SelectedRampWall = type;
            ResetRamp();
        }

        internal void LaunchRamp()
        {
            if (!RampReady) return;
            PrepareRampPlayback();
            rampReleased = true;
            runner.ReleaseFromStart();
            hud.RefreshRampControls();
        }

        void ResetRamp()
        {
            ResetImpactSequence(clearTargets: true);
            if (runner != null) Discard(runner.transform);
            trackDebrisSleep.Clear();
            Discard(rampWall);
            rampWall = Group("Crash wall", rampCourse);
            bool thicker = SelectedRampWall is RampWallType.Thick or RampWallType.Solid;
            float depth = PartSpec.Stud * (thicker ? 2 : 1);
            // Give each target the same impact plane.
            rampWall.localPosition = Vector3.forward * (RampWallZ + (depth - PartSpec.Stud) / 2);
            float wallHeight = WallCourses * PartSpec.Height;
            rampCameraWall = new Bounds(rampWall.TransformPoint(0, wallHeight / 2, 0),
                new Vector3(WallStuds * PartSpec.Stud, wallHeight + PartSpec.StudHeight, depth));
            switch (SelectedRampWall)
            {
                case RampWallType.Solid:
                    art.Box(rampWall, "Immovable barrier", Vector3.up * (wallHeight / 2),
                        new Vector3(WallStuds * PartSpec.Stud, wallHeight, depth), WorkshopPalette.Parts[1], solid: true);
                    break;
                case RampWallType.Cubes:
                    TrackBreakable target = BuildRampCubeWall();
                    RegisterImpactTarget(rampWall, target, rampCameraWall, target.PieceCount);
                    break;
                default:
                    VehicleAssembly bricks = thicker ? (thickRampWall ??= BuildBrickWall(true)) :
                        (standardRampWall ??= BuildBrickWall(false));
                    var wall = rampWall.gameObject.AddComponent<TestVehicle>();
                    wall.Assemble(bricks, art, controlled: false, clearance: .008f);
                    RegisterImpactTarget(rampWall, null, rampCameraWall, bricks.Parts.Count, wall);
                    break;
            }

            Bounds bounds = assembly.Parts[0].Bounds;
            foreach (VehiclePart part in assembly.Parts) bounds.Encapsulate(part.Bounds);
            runner = Group("Downhill vehicle", rampCourse).gameObject.AddComponent<TestVehicle>();
            Quaternion slope = Quaternion.Euler(RampEntryAngle, 0, 0);
            Vector3 entry = WorkshopArt.DownhillPoint(RampRadius, RampBottomZ, RampEntryAngle);
            float start = Mathf.Clamp(RampLead - Mathf.Max(0, -bounds.min.z) - .8f, 0, RampLead);
            runner.transform.localPosition = entry - slope * Vector3.forward * start - Vector3.right * bounds.center.x;
            runner.Assemble(assembly, art, controlled: false, frozen: true, clearance: .035f,
                orientation: slope, supportNormal: slope * Vector3.up);
            runner.ImpactEntered += OnHeavyImpact;
            runner.CollisionEntered += OnRampContact;
            rampReleased = RampHit = false;
            Physics.SyncTransforms();
            PrepareRampPlayback();
            UpdateCamera(true);
            hud.RefreshRampControls();
        }

        void PrepareRampPlayback()
        {
            GamePreferences prefs = GamePreferences.Current;
            if (impactPlayback == null && impactTargets.Count != 0 && prefs.ImpactSlowMotion && prefs.ImpactLead > 0)
                impactPlayback = new ImpactPlayback(view, rampWall, runner.transform);
        }

        TrackBreakable BuildRampCubeWall()
        {
            rampWall.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            var target = rampWall.gameObject.AddComponent<TrackBreakable>();
            target.DebrisSleep = trackDebrisSleep;
            for (int row = 0; row < WallCourses; row++)
            for (int col = 0; col < WallStuds; col++)
            {
                Vector3 center = new((col + .5f - WallStuds / 2f) * PartSpec.Stud,
                    (row + .5f) * PartSpec.Height + .008f, 0);
                PartPaint color = (col / 2 + row) % 4 == 0 ? PartPaint.White : PartPaint.Cyan;
                var brick = new VehiclePart(0, PartKind.Brick, center, Quaternion.identity, WheelRole.Free, color);
                target.Add(art.TrackBrick(rampWall, brick), brick.Mass);
            }
            return target;
        }

        void OnRampContact(Collider other)
        {
            if (!rampReleased || RampHit || other == null || !other.transform.IsChildOf(rampWall)) return;
            RampHit = true;
            runner.CollisionEntered -= OnRampContact;
            if (ImpactPlaybackActive) impactPlayback.MarkContact(Time.fixedTimeAsDouble);
            else hud.RefreshRampControls();
        }

        void UpdateRampInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                bool overHud = hud.Covers(mouse.position.ReadValue());
                bool heldOrbit = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
                if (!heldOrbit) rampOrbitDrag = false;
                else if (!overHud && !rampOrbitHeld) rampOrbitDrag = true;
                rampOrbitHeld = heldOrbit;
                if (rampOrbitDrag)
                {
                    Vector2 delta = GamePreferences.CameraMotion(mouse.delta.ReadValue());
                    rampYaw += delta.x * .24f;
                    rampPitch -= delta.y * .24f;
                }
                if (!overHud) rampZoom *= Mathf.Pow(.83f, WheelNotches(mouse.scroll.ReadValue().y));
            }
            if (Gamepad.current is Gamepad pad)
            {
                float dt = Time.unscaledDeltaTime;
                Vector2 look = GamePreferences.CameraMotion(pad.rightStick.ReadValue());
                rampYaw += look.x * 140 * dt;
                rampPitch -= look.y * 105 * dt;
                rampZoom *= Mathf.Exp((pad.leftTrigger.ReadValue() - pad.rightTrigger.ReadValue()) * dt * 1.5f);
                int direction = (pad.rightShoulder.wasPressedThisFrame ? 1 : 0) -
                    (pad.leftShoulder.wasPressedThisFrame ? 1 : 0);
                if (direction != 0)
                    SelectRampWall((RampWallType)(((int)SelectedRampWall + direction + RampWallTypeCount) % RampWallTypeCount));
                if (pad.buttonSouth.wasPressedThisFrame) LaunchRamp();
            }
            if (Keyboard.current?.enterKey.wasPressedThisFrame == true) LaunchRamp();
            rampPitch = Mathf.Clamp(rampPitch, 3, 82);
            rampZoom = Mathf.Clamp(rampZoom, .25f, 2.4f);
        }

        void UpdateRampCamera(bool immediate, float dt)
        {
            float orbit = immediate ? 1 : 1 - Mathf.Exp(-dt * 24);
            shownRampYaw = Mathf.Lerp(shownRampYaw, rampYaw, orbit);
            shownRampPitch = Mathf.Lerp(shownRampPitch, rampPitch, orbit);
            Quaternion rotation = Quaternion.Euler(shownRampPitch, shownRampYaw, 0);

            // Hold the final composition through impact instead of chasing bouncing fragments.
            if (!RampHitVisible)
                rampCameraCar = ImpactPlaybackActive ? impactPlayback.Car : CurrentRampCarBounds();
            Quaternion toCamera = Quaternion.Inverse(rotation);
            Bounds carFrame = RotateRampBounds(rampCameraCar, toCamera);
            Bounds frame = carFrame;
            frame.Encapsulate(RotateRampBounds(rampCameraWall, toCamera));

            Vector3 center = frame.center + Vector3.up * (.65f + frame.extents.y * .14f);
            float closeUp = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1, .45f, rampZoom));
            Vector3 target = rotation * Vector3.Lerp(center, carFrame.center, closeUp);
            float tanV = Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            float tanH = tanV * Mathf.Max(.2f, view.aspect);
            float overview = Mathf.Max(17, RampFrameDistance(frame, center, tanH * .75f, tanV * .71f)) *
                Mathf.Max(1, rampZoom);
            float closeDistance = Mathf.Max(5, RampFrameDistance(carFrame, carFrame.center, tanH * .84f, tanV * .80f)) *
                (.5f + rampZoom);
            float wantedDistance = Mathf.Lerp(overview, closeDistance, closeUp);
            if (immediate)
            {
                rampLookCenter = target;
                shownRampDistance = wantedDistance;
                rampLookVelocity = Vector3.zero;
                rampZoomVelocity = 0;
            }
            else
            {
                rampLookCenter = Vector3.SmoothDamp(rampLookCenter, target, ref rampLookVelocity, .12f,
                    Mathf.Infinity, dt);
                shownRampDistance = Mathf.SmoothDamp(shownRampDistance, wantedDistance, ref rampZoomVelocity,
                    .30f, Mathf.Infinity, dt);
            }

            // In a close-up the wall can leave the frame, while the car stays outside the near plane.
            Vector3 currentCenter = toCamera * rampLookCenter;
            float overviewLimit = RampFrameDistance(frame, currentCenter, tanH * .91f, tanV * .81f);
            float nearLimit = currentCenter.z - carFrame.min.z + .45f;
            float safeDistance = Mathf.Lerp(overviewLimit, nearLimit, closeUp);
            float distance = Mathf.Max(shownRampDistance, safeDistance);
            view.transform.SetPositionAndRotation(rampLookCenter - rotation * Vector3.forward * distance, rotation);
            view.farClipPlane = Mathf.Max(145, distance + 95);
        }

        Bounds CurrentRampCarBounds()
        {
            Transform body = runner.Body.transform;
            Bounds bounds = RotateRampBounds(runner.ChaseBounds, body.rotation);
            bounds.center += body.position;
            return bounds;
        }

        static float RampFrameDistance(Bounds frame, Vector3 center, float tanH, float tanV)
        {
            Vector3 offset = center - frame.center;
            float horizontal = (frame.extents.x + Mathf.Abs(offset.x)) / tanH;
            float vertical = (frame.extents.y + Mathf.Abs(offset.y)) / tanV;
            return Mathf.Max(horizontal, vertical) + center.z - frame.min.z;
        }

        static Bounds RotateRampBounds(Bounds bounds, Quaternion rotation)
        {
            Vector3 right = rotation * Vector3.right * bounds.extents.x;
            Vector3 up = rotation * Vector3.up * bounds.extents.y;
            Vector3 forward = rotation * Vector3.forward * bounds.extents.z;
            Vector3 extents = new(
                Mathf.Abs(right.x) + Mathf.Abs(up.x) + Mathf.Abs(forward.x),
                Mathf.Abs(right.y) + Mathf.Abs(up.y) + Mathf.Abs(forward.y),
                Mathf.Abs(right.z) + Mathf.Abs(up.z) + Mathf.Abs(forward.z));
            return new Bounds(rotation * bounds.center, extents * 2);
        }

        void EndRamp()
        {
            if (!RampMode) return;
            Discard(rampWall);
            rampWall = null;
            rampCourse.gameObject.SetActive(false);
        }

        static VehicleAssembly BuildBrickWall(bool thick)
        {
            var wall = new VehicleAssembly();
            void Lay(int course, int left, int width)
            {
                PartKind kind = thick ? (width == 4 ? PartKind.Brick24 : PartKind.Brick22) :
                    (width == 4 ? PartKind.Brick14 : PartKind.Beam);
                Vector3 center = new((left + width / 2f - WallStuds / 2f) * PartSpec.Stud,
                    (course + .5f) * PartSpec.Height, 0);
                PartPaint paint = thick ? (course % 3 == 0 ? PartPaint.Yellow : PartPaint.Orange) : PartPaint.Catalog;
                if (!wall.Place(wall.NewPart(kind, paint: paint).At(center, Quaternion.Euler(0, 90, 0))))
                    throw new System.InvalidOperationException($"Failed to connect crash wall brick at {course}, {left}");
            }

            // Each brick in the second course joins the two bricks beneath it.
            Lay(0, 0, 4);
            for (int left = 4; left < WallStuds; left += 4)
            {
                Lay(1, left - 2, 4);
                Lay(0, left, 4);
            }
            Lay(1, 0, 2);
            Lay(1, WallStuds - 2, 2);
            for (int course = 2; course < WallCourses; course++)
            {
                int offset = course % 2 * 2;
                if (offset > 0) Lay(course, 0, 2);
                for (int left = offset; left + 4 <= WallStuds; left += 4) Lay(course, left, 4);
                if (offset > 0) Lay(course, WallStuds - 2, 2);
            }
            return wall;
        }
    }
}
