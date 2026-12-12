using System;
using UnityEngine;

namespace BrickShift
{
    // The boom, look direction and lens have independent responses. The interpolated
    // body translation carries the rig so damping never has to catch up with road speed.
    internal sealed class DriveChaseCamera
    {
        const float BasePitch = 19;
        const float OrbitIdleTime = 1.1f;
        const float CollisionRadius = .24f;
        const float ObstaclePreviewTime = .32f;
        const float ObstacleReleaseDelay = .24f;
        const int WorldLayers = Physics.DefaultRaycastLayers;

        static readonly Vector2[] EscapeAngles =
        {
            new(-24, 0), new(24, 0), new(-46, 0), new(46, 0), new(-70, 0), new(70, 0),
            new(0, 22), new(0, 42)
        };

        RaycastHit[] hits = new RaycastHit[32];
        Collider[] overlaps = new Collider[16];
        Transform scenery, debris;
        float trackSpan;
        TestVehicle target;
        Rigidbody targetBody;
        Vector3 lastPosition;
        Vector2 orbitTarget;
        float orbitIdle;
        float bodyHeading;
        float backingTime, backingDistance;
        bool reversing, mobile;
        Spring localCenterX, localCenterY, localCenterZ, centerY, height, width, length;
        Spring boomYaw, grade, lookAcross, lookHeight, orbitYaw, orbitPitch, speedBlend, lens, boomLength;
        Spring dodgeYaw, dodgePitch, clearance, obstructionFraming;
        Vector2 obstacleAngle;
        float unobstructedTime;

        internal void Orbit(Vector2 degrees, bool held)
        {
            if (degrees.sqrMagnitude > .0001f)
            {
                if (orbitIdle >= OrbitIdleTime) orbitTarget = new Vector2(orbitYaw.Value, orbitPitch.Value);
                orbitTarget.x = Mathf.DeltaAngle(0, orbitTarget.x + degrees.x);
                orbitTarget.y = Mathf.Clamp(orbitTarget.y + degrees.y, -21, 37);
                orbitIdle = 0;
            }
            if (held) orbitIdle = 0;
        }

        internal void Update(Camera camera, TestVehicle vehicle, Transform world, Transform looseParts,
            float throttle, float steering, float zoom, float dt, bool reset)
        {
            reset |= target != vehicle;
            target = vehicle;
            debris = looseParts;
            if (scenery != world)
            {
                scenery = world;
                Bounds visibleTrack = new(world.position, Vector3.zero);
                foreach (Renderer renderer in world.GetComponentsInChildren<Renderer>())
                    if (debris == null || !renderer.transform.IsChildOf(debris))
                        visibleTrack.Encapsulate(renderer.bounds);
                trackSpan = visibleTrack.size.magnitude;
            }
            if (dt <= 0 && !reset) return;

            Rigidbody currentBody = vehicle.Body;
            bool bodyChanged = targetBody != currentBody;
            targetBody = currentBody;
            Transform body = currentBody.transform;
            Bounds bounds = vehicle.ChaseBounds;
            Vector3 velocity = currentBody.linearVelocity;
            velocity.y = 0;
            float speed = velocity.magnitude;
            bool grounded = vehicle.GroundedWheels > 0;
            bool upright = body.up.y > .45f && !vehicle.ChaseTargetIsWheel;
            Vector3 forward = body.forward;
            if ((reset || (bodyChanged && !vehicle.ChaseTargetIsWheel) || (grounded && upright)) &&
                forward.x * forward.x + forward.z * forward.z > .1f)
                bodyHeading = Heading(forward);

            if (reset)
            {
                orbitIdle = OrbitIdleTime;
                orbitTarget = Vector2.zero;
                mobile = false;
            }
            if (reset || bodyChanged)
            {
                reversing = false;
                backingTime = backingDistance = 0;
            }

            float motionHeading = speed > .1f ? Heading(velocity) : bodyHeading;
            float longitudinal = Vector3.Dot(velocity, Direction(bodyHeading));
            bool backing = longitudinal < -2.8f && -longitudinal > speed * .67f;
            if (grounded && upright)
            {
                if (longitudinal > 2.8f || (longitudinal > -1 && throttle > .15f)) reversing = false;
                // Require both sustained reverse input and actual travel before changing sides.
                if (!reversing && backing && throttle < -.15f)
                {
                    backingTime += dt;
                    backingDistance -= longitudinal * dt;
                    reversing = backingTime >= .6f && backingDistance >= 7;
                }
                else backingTime = backingDistance = 0;
            }
            if (!upright)
            {
                reversing = false;
                backingTime = backingDistance = 0;
            }
            mobile = speed > (mobile ? 3 : 6);

            float driveHeading = bodyHeading + (reversing ? 180 : 0);
            float movementWeight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(4, 25, speed));
            float corneringWeight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(12, 75, speed));
            bool holdingForwardView = backing && !reversing && upright;
            float slip = holdingForwardView ? 0 :
                Mathf.Clamp(Mathf.DeltaAngle(driveHeading, motionHeading), -82, 82) * movementWeight;
            float wantedYaw = driveHeading + slip * Mathf.Lerp(.24f, .72f, corneringWeight);
            if ((!grounded || !upright) && !holdingForwardView)
                wantedYaw = mobile ? motionHeading : reset ? bodyHeading : boomYaw.Value;

            float boomResponse = 12;
            if (grounded && upright && Mathf.Abs(Mathf.DeltaAngle(boomYaw.Value, driveHeading)) < 100)
                boomResponse = Mathf.Lerp(9, 7.5f, corneringWeight);
            if (reversing && upright)
                boomResponse = 4.5f;
            boomYaw.Angle(wantedYaw, boomResponse, dt, reset);
            orbitIdle += dt;
            bool orbiting = orbitIdle < OrbitIdleTime;
            orbitYaw.Angle(orbiting ? orbitTarget.x : 0, orbiting ? 26 : 8, dt, reset);
            orbitPitch.Step(orbiting ? orbitTarget.y : 0, orbiting ? 26 : 8, dt, reset);
            float manual = Mathf.Clamp01(Mathf.Max(Mathf.Abs(orbitYaw.Value) / 50, Mathf.Abs(orbitPitch.Value) / 25));
            float yaw = boomYaw.Value + orbitYaw.Value;
            float gradePitch = grounded && upright
                ? -Mathf.Clamp(forward.y * 12, -6, 6) * movementWeight
                : 0;
            grade.Step(gradePitch, 8, dt, reset);
            float chasePitch = Mathf.Clamp(BasePitch + grade.Value, 3, 60);
            float pitch = Mathf.Clamp(chasePitch + orbitPitch.Value, 3, 60);

            // Detect topology changes through the cached local bounds. The slower inward
            // response lets several losses during a crash settle as one reframing.
            Vector3 half = bounds.extents;
            width.Step(half.x, half.x > width.Value ? 16 : 3.8f, dt, reset);
            height.Step(half.y, half.y > height.Value ? 16 : 3.8f, dt, reset);
            length.Step(half.z, half.z > length.Value ? 16 : 3.8f, dt, reset);
            Vector3 extent = new(width.Value, height.Value, length.Value);
            float size = Mathf.Max(1, extent.magnitude);
            Vector3 bodyPosition = body.position;
            // Filter size changes in chassis space so the pivot keeps up with the
            // visible center of an asymmetric build when the chassis turns.
            localCenterX.Step(bounds.center.x, 12, dt, reset);
            localCenterY.Step(bounds.center.y, 12, dt, reset);
            localCenterZ.Step(bounds.center.z, 12, dt, reset);
            Vector3 center = bodyPosition + body.rotation * new Vector3(localCenterX.Value, localCenterY.Value, localCenterZ.Value);
            float targetY = center.y;
            centerY.Step(targetY, grounded ? 17 : 22, dt, reset);
            centerY.LimitError(targetY, size * (grounded ? .14f : .22f));
            Vector3 pivot = new(center.x, centerY.Value, center.z);

            speedBlend.Step(Mathf.InverseLerp(7, 105, speed),
                speed > 7 + speedBlend.Value * 98 ? 5 : 8, dt, reset);
            lens.Step(GamePreferences.Current.DrivingFov + 7 * speedBlend.Value, 7, dt, reset);
            float tanV = Mathf.Tan(lens.Value * .5f * Mathf.Deg2Rad);
            float tanH = tanV * Mathf.Max(.1f, camera.aspect);
            float chaseCarY = .30f - .035f * speedBlend.Value;

            // Give brief steering corrections little screen movement. A sustained
            // corner can use more of the frame as speed and the preview build up.
            float preview = Mathf.Min(speed * .24f, size * 2.4f);
            float turn = grounded && upright && mobile
                ? vehicle.CameraTurnLead(steering, preview) * (reversing ? -1 : 1)
                : 0;
            float previewYaw = !grounded || !upright ? wantedYaw : driveHeading + slip + turn;
            Vector3 travel = Direction(boomYaw.Value) * (size * .72f) + Direction(previewYaw) * preview;
            float lead = Mathf.DeltaAngle(boomYaw.Value, Heading(travel));
            float leadLimit = Mathf.Min(12, Mathf.Atan(tanH * .34f) * Mathf.Rad2Deg);
            float screenLead = Mathf.Tan(Mathf.Clamp(lead, -leadLimit, leadLimit) * Mathf.Deg2Rad) / tanH;
            lookAcross.Step(screenLead * corneringWeight * (holdingForwardView ? 0 : 1), 5.5f, dt, reset);
            float chaseLookYaw = Mathf.Atan(tanH * lookAcross.Value) * Mathf.Rad2Deg;
            float lookYaw = Mathf.Atan(tanH * lookAcross.Value * (1 - manual)) * Mathf.Rad2Deg;
            lookHeight.Step(1 - 2 * chaseCarY, 20, dt, reset);
            float screenHeight = Mathf.Lerp(lookHeight.Value, .02f, manual);

            Quaternion facing = Quaternion.Euler(0, bodyHeading, 0);
            // Fit an upright proxy during normal driving. A rolling or airborne build
            // uses its rendered orientation to avoid cutting off corners mid-stunt.
            if (!upright || !grounded) facing = body.rotation;
            // Frame the chase from its neutral pose so orbiting cannot shorten the boom.
            float fit = FitDistance(facing, extent, boomYaw.Value, chasePitch, chaseLookYaw, lookHeight.Value, tanH, tanV);
            float minimum = Mathf.Max(3.2f, fit);
            float distance = minimum * zoom * Mathf.Lerp(1.10f, 1.31f, speedBlend.Value);
            boomLength.Step(distance, distance > boomLength.Value ? 15 : 6, dt, reset);
            float requested = Mathf.Max(minimum * .82f, boomLength.Value);
            if (manual > 0)
            {
                // A long build may need extra room when it is seen broadside.
                float orbitFit = FitDistance(facing, extent, yaw, pitch, lookYaw, screenHeight, tanH, tanV);
                requested = Mathf.Max(requested, orbitFit * .82f);
            }
            camera.farClipPlane = Mathf.Max(145, trackSpan + requested + 10);

            Vector3 advance = Vector3.ClampMagnitude(velocity * (Time.timeScale * ObstaclePreviewTime), requested * 1.5f);
            Vector3 position = ResolveObstacles(pivot, advance, yaw, pitch, requested, dt, reset, grounded);
            Vector3 toCar = pivot - position;
            float crowding = 1 - Mathf.InverseLerp(minimum * .36f, minimum * .86f, toCar.magnitude);
            obstructionFraming.Step(crowding, crowding > obstructionFraming.Value ? 26 : 7, dt, reset);
            camera.fieldOfView = lens.Value + 16 * obstructionFraming.Value;
            float finalTan = Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            float angle = toCar.x * toCar.x + toCar.z * toCar.z > .0001f ? Heading(toCar) : yaw;
            float finalYaw = angle + lookYaw * (1 - obstructionFraming.Value);
            float centerPitch = Mathf.Atan2(-toCar.y, Vector3.Dot(toCar, Direction(finalYaw))) * Mathf.Rad2Deg;
            float finalPitch = centerPitch - Mathf.Atan(screenHeight * (1 - obstructionFraming.Value) * finalTan) *
                Mathf.Rad2Deg;
            camera.transform.SetPositionAndRotation(position, Quaternion.Euler(finalPitch, finalYaw, 0));
        }

        static float FitDistance(Quaternion facing, Vector3 extent, float yaw, float pitch, float lead,
            float screenHeight, float tanH, float tanV)
        {
            Vector3 arm = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            Quaternion view = Quaternion.Euler(pitch - Mathf.Atan(screenHeight * tanV) * Mathf.Rad2Deg, yaw + lead, 0);
            Quaternion inverse = Quaternion.Inverse(view);
            Vector3 centerPerUnit = inverse * arm;
            Quaternion localToView = inverse * facing;
            float distance = 0;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = localToView * new Vector3(
                    (corner & 1) == 0 ? -extent.x : extent.x,
                    (corner & 2) == 0 ? -extent.y : extent.y,
                    (corner & 4) == 0 ? -extent.z : extent.z);
                // Solve the four linear frustum inequalities for distance along the arm.
                float x = tanH * .73f;
                float y = tanV * .77f;
                distance = Mathf.Max(distance, FitEdge(point.x, point.z, centerPerUnit.x, centerPerUnit.z, x));
                distance = Mathf.Max(distance, FitEdge(-point.x, point.z, -centerPerUnit.x, centerPerUnit.z, x));
                distance = Mathf.Max(distance, FitEdge(point.y, point.z, centerPerUnit.y, centerPerUnit.z, y));
                distance = Mathf.Max(distance, FitEdge(-point.y, point.z, -centerPerUnit.y, centerPerUnit.z, y));
            }
            return distance;
        }

        static float FitEdge(float side, float depth, float centerSide, float centerDepth, float slope) =>
            (side - slope * depth) / Mathf.Max(.01f, slope * centerDepth - centerSide);

        Vector3 ResolveObstacles(Vector3 pivot, Vector3 advance, float yaw, float pitch, float distance, float dt,
            bool reset, bool grounded)
        {
            if (reset)
            {
                obstacleAngle = Vector2.zero;
                unobstructedTime = 0;
            }

            Vector3 origin = pivot;
            if (OverlapsScenery(origin))
            {
                // A cast cannot report the collider it starts inside. Try below an
                // overhead deck first, then above a road surface or bank.
                origin = pivot - Vector3.up * (CollisionRadius * 2);
                if (OverlapsScenery(origin))
                {
                    origin = pivot + Vector3.up * (CollisionRadius * 2);
                    if (OverlapsScenery(origin))
                    {
                        if (!reset && !OverlapsScenery(lastPosition)) return lastPosition;
                        origin = pivot;
                    }
                }
            }

            Vector3 ahead = origin + advance;
            Vector3 halfway = origin + advance * .5f;
            bool anticipate = advance.sqrMagnitude > .04f;
            bool previewOverlaps = false;
            if (anticipate)
            {
                previewOverlaps = ValidatePreviewOrigins();
            }

            bool ValidatePreviewOrigins()
            {
                bool halfwayOverlaps = OverlapsScenery(halfway);
                bool aheadOverlaps = OverlapsScenery(ahead);
                if (halfwayOverlaps) halfway = origin;
                if (aheadOverlaps) ahead = halfway;
                return halfwayOverlaps || aheadOverlaps;
            }

            float Probe(Vector2 angle)
            {
                Vector3 arm = Arm(yaw + angle.x, pitch + angle.y);
                float clear = ClearDistance(origin, arm, distance);
                if (anticipate && halfway != origin) clear = Mathf.Min(clear, ClearDistance(halfway, arm, distance));
                if (anticipate && ahead != halfway) clear = Mathf.Min(clear, ClearDistance(ahead, arm, distance));
                return clear;
            }

            float straight = Probe(Vector2.zero);
            if (grounded && anticipate && (previewOverlaps || straight < distance - .04f) &&
                TryGetSupportHeight(pivot + Vector3.up * CollisionRadius, distance * .5f, out float support))
            {
                // Follow reachable road height across short steps. A horizontal
                // projection can put the future pivot beneath the ramp it will climb.
                // Limiting each height change keeps a deck above the car out of this path.
                int stepsPerHalf = Mathf.Clamp(Mathf.CeilToInt(advance.magnitude / 5), 1, 8);
                Vector3 step = advance / (2 * stepsPerHalf);
                float stepHeight = Mathf.Min(1.8f, .1f + .7f * step.magnitude);
                float roadHeight = support;
                float halfwayHeight = support;
                for (int i = 1; i <= 2 * stepsPerHalf; i++)
                {
                    Vector3 sample = pivot + step * i;
                    sample.y = roadHeight + stepHeight;
                    if (!TryGetSupportHeight(sample, 2 * stepHeight, out float nextHeight)) break;
                    roadHeight = nextHeight;
                    if (i <= stepsPerHalf) halfwayHeight = roadHeight;
                }
                halfway = origin + advance * .5f + Vector3.up * (halfwayHeight - support);
                ahead = origin + advance + Vector3.up * (roadHeight - support);
                ValidatePreviewOrigins();
                straight = Probe(Vector2.zero);
            }
            if (straight >= distance - .04f)
            {
                unobstructedTime += dt;
                if (unobstructedTime >= ObstacleReleaseDelay) obstacleAngle = Vector2.zero;
            }
            else
            {
                unobstructedTime = 0;
                // A clear level boom identifies an overhead obstruction. Keep the
                // heading and find the highest pitch with room under the deck.
                Vector2 level = new(0, -pitch);
                float levelRoom = Probe(level);
                if (levelRoom >= distance - .04f)
                {
                    float low = 0, high = pitch;
                    for (int step = 0; step < 5; step++)
                    {
                        float middle = (low + high) / 2;
                        if (Probe(new Vector2(0, middle - pitch)) >= distance - .04f) low = middle;
                        else high = middle;
                    }
                    obstacleAngle = new Vector2(0, Mathf.Max(0, low - 2) - pitch);
                }
                else
                {
                    Vector2 best = Vector2.zero;
                    float bestScore = straight;
                    Consider(level, levelRoom);
                    foreach (Vector2 angle in EscapeAngles) Consider(angle, Probe(angle));
                    obstacleAngle = best;

                    void Consider(Vector2 angle, float room)
                    {
                        float score = room - distance * (.035f + angle.magnitude * .0018f);
                        // Keep the chosen side until a different angle offers appreciably more room.
                        if (angle == obstacleAngle) score += distance * .06f;
                        if (score <= bestScore) return;
                        best = angle;
                        bestScore = score;
                    }
                }
            }

            float response = obstacleAngle == Vector2.zero ? 7 : 20;
            dodgeYaw.Step(obstacleAngle.x, response, dt, reset);
            dodgePitch.Step(obstacleAngle.y, response, dt, reset);
            Vector3 direction = Arm(yaw + dodgeYaw.Value, pitch + dodgePitch.Value);
            float clear = ClearDistance(origin, direction, distance);
            float compression = distance - clear;
            if (straight < distance - .04f && anticipate && halfway != origin)
                compression = Mathf.Max(compression, .55f * (distance - ClearDistance(halfway, direction, distance)));
            // Ease the planned compression and enforce the real clearance each frame.
            clearance.Step(compression, compression > clearance.Value ? 22 : 7, dt, reset);
            lastPosition = origin + direction * Mathf.Clamp(distance - clearance.Value, 0, clear);
            return lastPosition;
        }

        static Vector3 Arm(float yaw, float pitch) => Quaternion.Euler(Mathf.Min(78, pitch), yaw, 0) * Vector3.back;

        bool IsScenery(Collider collider)
        {
            Transform item = collider.transform;
            return item.IsChildOf(scenery) && (debris == null || !item.IsChildOf(debris));
        }

        bool OverlapsScenery(Vector3 position)
        {
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(position, CollisionRadius, overlaps, WorldLayers,
                QueryTriggerInteraction.Ignore)) == overlaps.Length)
                Array.Resize(ref overlaps, overlaps.Length * 2);
            for (int i = 0; i < count; i++)
                if (IsScenery(overlaps[i])) return true;
            return false;
        }

        bool TryGetSupportHeight(Vector3 origin, float distance, out float height)
        {
            int count;
            while ((count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, distance, WorldLayers,
                QueryTriggerInteraction.Ignore)) == hits.Length)
                Array.Resize(ref hits, hits.Length * 2);
            height = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.point.y <= height || hit.normal.y < .65f || !IsScenery(hit.collider) ||
                    !hit.collider.TryGetComponent<TrackSurfaceTag>(out _)) continue;
                height = hit.point.y;
            }
            return height > float.NegativeInfinity;
        }

        float ClearDistance(Vector3 origin, Vector3 direction, float distance)
        {
            int count;
            while ((count = Physics.SphereCastNonAlloc(origin, CollisionRadius, direction, hits, distance,
                WorldLayers, QueryTriggerInteraction.Ignore)) == hits.Length)
                Array.Resize(ref hits, hits.Length * 2);
            for (int i = 0; i < count; i++)
                if (IsScenery(hits[i].collider)) distance = Mathf.Min(distance, Mathf.Max(0, hits[i].distance - .08f));
            return distance;
        }

        static float Heading(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        static Vector3 Direction(float yaw) => Quaternion.Euler(0, yaw, 0) * Vector3.forward;

        struct Spring
        {
            public float Value { get; private set; }
            float velocity;

            public void Snap(float goal)
            {
                Value = goal;
                velocity = 0;
            }

            public void LimitError(float goal, float limit)
            {
                float limited = Mathf.Clamp(Value, goal - limit, goal + limit);
                if (limited != Value) Snap(limited);
            }

            public void Angle(float goal, float rate, float dt, bool reset)
            {
                Step(Value + Mathf.DeltaAngle(Value, goal), rate, dt, reset);
                Value = Mathf.DeltaAngle(0, Value);
            }

            public void Step(float goal, float rate, float dt, bool reset)
            {
                if (reset)
                {
                    Snap(goal);
                    return;
                }
                // Exact solution of x'' + 2*w*x' + w^2*(x - goal) = 0 over this frame.
                float error = Value - goal;
                float momentum = velocity + rate * error;
                float decay = Mathf.Exp(-rate * dt);
                Value = goal + (error + momentum * dt) * decay;
                velocity = (velocity - rate * momentum * dt) * decay;
            }
        }
    }
}
