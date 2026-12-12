using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BrickShift
{
    public sealed partial class BrickShiftGame
    {
        const float HeavyImpactSpeed = 24;
        const int HeavyImpactPieces = 96;
        const float ImpactPredictionInterval = .025f;
        const float ImpactCameraRadius = .24f;
        static readonly float[] ImpactRailAngles = { 62, 48, 34, 19 };
        const float ImpactDollyClosestDistance = .43f;
        static readonly float[] ImpactDollyEndDistances = { ImpactDollyClosestDistance, .55f, .69f };
        static readonly Vector2[] ImpactRailSizes = { new(1, 0), new(1.3f, 2) };

        sealed class ImpactTarget
        {
            public Transform Root;
            public TrackBreakable Breakable;
            public TestVehicle Structure;
            public Bounds Bounds;
            public bool Triggered;
        }

        readonly List<ImpactTarget> impactTargets = new();
        readonly RaycastHit[] impactCameraHits = new RaycastHit[64];
        readonly Collider[] impactCameraOverlaps = new Collider[24];
        ImpactTarget impactShotTarget;
        TrackBreakable impactPreparationTarget;
        float impactBlend, impactTimeFactor = 1, impactConfirmedAt, impactCooldown;
        float impactFrameTime = 1f / 60, impactFrameBaseline = 1f / 60;
        float impactLastPrediction, nextImpactPrediction, impactStableSince, impactLastFracture;
        float impactShotElapsed, impactPhaseProgress, impactPhaseStart, impactShotFov, impactRailDuration;
        float impactPhaseWeight, impactCameraStartFov;
        Pose impactCameraStart;
        bool impactConfirmed, impactPreview, impactRailTried, impactRailFound;
        bool impactDolly, impactRecovering, impactAnimating;
        Vector3 impactTargetPoint, impactDirection, impactRailContact, impactRailStart, impactRailEnd;
        Vector3 impactFocus;
        float ImpactFrameStep => Mathf.Min(.06f, Time.unscaledDeltaTime);
        UniversalAdditionalCameraData impactGradeCamera;
        Volume impactGrade;
        VolumeProfile impactGradeProfile;
        ImpactPlayback impactPlayback;
        Coroutine impactCapture;
        bool impactPlaybackStarted;
        float impactVisibleContactAt;
        static readonly WaitForFixedUpdate AfterPhysics = new();
        bool ImpactPlaybackActive => impactPlayback?.Active == true;

        void BeginBufferedImpact()
        {
            if (impactPlayback == null || impactPlaybackStarted) return;
            impactPlaybackStarted = true;
            impactVisibleContactAt = float.PositiveInfinity;
            impactPlayback.Begin(Time.timeAsDouble - Time.fixedDeltaTime, CurrentRampCarBounds(), runner.Speed,
                runner.GroundedWheels);
            BrickAudio.DeferImpactSound = impactPlayback.DeferSound;
            impactCapture = StartCoroutine(CaptureImpact());
        }

        IEnumerator CaptureImpact()
        {
            while (true)
            {
                // Capture after the native fixed step and its collision callbacks.
                yield return AfterPhysics;
                impactPlayback.Capture(Time.fixedTimeAsDouble, CurrentRampCarBounds(), runner.Speed,
                    runner.GroundedWheels);
            }
        }

        void StopBufferedImpact(bool finishSounds = false)
        {
            if (impactCapture != null) StopCoroutine(impactCapture);
            impactCapture = null;
            if (impactPlayback == null) return;
            if (BrickAudio.DeferImpactSound == impactPlayback.DeferSound) BrickAudio.DeferImpactSound = null;
            impactPlayback.Stop(finishSounds);
            if (finishSounds && RampHit) hud.RefreshRampControls();
        }

        float PhysicsImpactFactor()
        {
            if (!ImpactPlaybackActive) return impactTimeFactor;
            if (impactTimeFactor >= .98f && (impactRecovering || impactBlend == 0 || !impactPreview))
                return .68f; // Let the display catch up while physics continues.
            float lead = (float)impactPlayback.Lead;
            float targetLead = .20f * BaseSimulationSpeed + 2 * Time.fixedDeltaTime;
            return Mathf.Lerp(1, impactTimeFactor * .65f, Mathf.InverseLerp(targetLead * .55f, targetLead, lead));
        }

        void AdvanceBufferedImpact(float realTime, bool reserveFrames)
        {
            if (!ImpactPlaybackActive) return;
            bool hadContact = impactPlayback.ContactShown;
            // Keep a minimum runway even when a long frame exhausts the fixed-step budget.
            double reserve = reserveFrames ? .075f * BaseSimulationSpeed + 2 * Time.fixedDeltaTime : 0;
            impactPlayback.Advance(realTime * BaseSimulationSpeed * impactTimeFactor, reserve);
            if (!hadContact && impactPlayback.ContactShown)
            {
                impactVisibleContactAt = Time.unscaledTime;
                hud.RefreshRampControls();
            }
            // The first attack frame has zero blend and only one sample. It still needs to build its lead.
            if (!reserveFrames && impactBlend == 0 && impactPlayback.Lead <= Time.fixedDeltaTime * .75)
                StopBufferedImpact(finishSounds: true);
        }

        void CreateImpactGrade()
        {
            impactGradeCamera = view.GetUniversalAdditionalCameraData();
            impactGrade = view.gameObject.AddComponent<Volume>();
            impactGrade.isGlobal = true;
            impactGrade.priority = 10;
            impactGrade.weight = 0;
            impactGradeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            impactGrade.sharedProfile = impactGradeProfile;

            var color = impactGradeProfile.Add<ColorAdjustments>(false);
            color.contrast.Override(11);
            color.saturation.Override(-13);
            color.postExposure.Override(-.08f);

            var balance = impactGradeProfile.Add<WhiteBalance>(false);
            balance.temperature.Override(-8);
            var vignette = impactGradeProfile.Add<Vignette>(false);
            vignette.intensity.Override(.19f);
            vignette.smoothness.Override(.54f);
        }

        void RegisterImpactTarget(Transform root, TrackBreakable breakable, Bounds bounds, int pieceCount,
            TestVehicle structure = null)
        {
            if (pieceCount < HeavyImpactPieces) return;
            impactTargets.Add(new ImpactTarget { Root = root, Breakable = breakable, Structure = structure, Bounds = bounds });
        }

        void ResetImpactSequence(bool clearTargets = false)
        {
            StopBufferedImpact();
            if (clearTargets)
                impactTargets.Clear();
            if (clearTargets || !GamePreferences.Current.ImpactSlowMotion)
            {
                impactPlayback?.Dispose();
                impactPlayback = null;
            }
            impactPlaybackStarted = false;
            impactPreparationTarget = null;
            impactShotTarget = null;
            impactConfirmed = impactPreview = impactRailFound = impactRecovering = impactAnimating = false;
            impactBlend = impactCooldown = nextImpactPrediction = 0;
            impactTimeFactor = 1;
            SetImpactGrade(0);
            ApplySimulationClock();
        }

        void TickImpactSequence()
        {
            GamePreferences prefs = GamePreferences.Current;
            if (optionsOpen || runner == null || StrengthMode || !prefs.ImpactSlowMotion || impactTargets.Count == 0) return;

            float now = Time.unscaledTime;
            float dt = ImpactFrameStep;
            impactFrameTime = Mathf.Lerp(impactFrameTime, Time.unscaledDeltaTime, 1 - Mathf.Exp(-10 * dt));
            if (impactShotTarget == null)
                impactFrameBaseline = Mathf.Lerp(impactFrameBaseline, Mathf.Min(.12f, impactFrameTime), 1 - Mathf.Exp(-2 * dt));

            bool armed = false;
            bool slow = false;
            if (impactConfirmed)
            {
                float lastFracture = Mathf.Max(runner.LastFractureTime,
                    impactShotTarget.Structure != null ? impactShotTarget.Structure.LastFractureTime : float.NegativeInfinity);
                bool buildingDebris = false;
                foreach (ImpactTarget target in impactTargets)
                {
                    if (target.Breakable == null) continue;
                    buildingDebris |= target.Breakable.HasPendingDebris;
                    lastFracture = Mathf.Max(lastFracture, target.Breakable.LastReleaseTime);
                }

                bool frameStable = impactFrameTime < Mathf.Max(.021f, impactFrameBaseline * 1.28f);
                if (buildingDebris || !frameStable || lastFracture > impactLastFracture) impactStableSince = now;
                impactLastFracture = lastFracture;
                float shotContact = ImpactPlaybackActive ? impactVisibleContactAt : impactConfirmedAt;
                bool minimumShot = now - shotContact < prefs.ImpactHold || impactPhaseProgress < 1;
                bool waitingForFrames = now - impactStableSince < .10f && now - impactConfirmedAt < 2.8f;
                bool busy = buildingDebris || waitingForFrames;
                slow = !impactRecovering && (minimumShot || busy);
            }
            else if (now >= impactCooldown)
            {
                if (now >= nextImpactPrediction)
                {
                    nextImpactPrediction = now + ImpactPredictionInterval;
                    if (TryPredictImpact(out ImpactTarget target, out Vector3 point, out bool near, out bool cue))
                    {
                        impactPreparationTarget = target.Breakable;
                        if (near && (impactShotTarget == null || impactShotTarget == target))
                        {
                            if (impactShotTarget == null) BeginImpactShot(target, point, runner.Body.linearVelocity);
                            impactTargetPoint = point;
                            impactPreview |= cue;
                            impactLastPrediction = now;
                            if (cue) BeginBufferedImpact();
                        }
                    }
                    else impactPreparationTarget = null;
                }
                // The ramp's selected target is known before launch, even with no visual lead.
                TrackBreakable preparing = RampMode ? impactTargets[0].Breakable : impactPreparationTarget;
                if (preparing != null) preparing.PrepareDebris();
                armed = impactShotTarget != null && now - impactLastPrediction < .10f;
                slow = armed && impactPreview && !impactRecovering;
            }

            if (impactShotTarget != null)
            {
                if (slow || impactBlend > 0) AdvanceImpactEnvelope(slow, dt, prefs);
                if (!armed && !slow && impactBlend == 0)
                {
                    if (impactConfirmed) impactCooldown = now + .55f;
                    impactConfirmed = impactAnimating = false;
                    impactShotTarget = null;
                }
            }

            impactTimeFactor = Mathf.Lerp(1, prefs.ImpactSpeed, impactBlend);
            AdvanceBufferedImpact(dt, slow);
            ApplySimulationClock();
            SetImpactGrade(impactBlend * prefs.ImpactPresentation);
        }

        void AdvanceImpactEnvelope(bool slow, float dt, GamePreferences prefs)
        {
            if (!impactAnimating || slow == impactRecovering)
            {
                impactAnimating = true;
                impactRecovering = !slow;
                impactPhaseStart = impactBlend;
                impactPhaseProgress = impactPhaseWeight = 0;
                // Start at the last rendered pose, before the gameplay camera is updated for this frame.
                view.transform.GetPositionAndRotation(out impactCameraStart.position, out impactCameraStart.rotation);
                impactCameraStartFov = view.fieldOfView;
                return;
            }

            float duration = slow ? prefs.ImpactAttack : prefs.ImpactReturn;
            float t = impactPhaseProgress = Mathf.Clamp01(impactPhaseProgress + dt / duration);
            // Softer start and finish on recovery than on the push toward the impact.
            impactPhaseWeight = slow ? Mathf.SmoothStep(0, 1, t) : t * t * t * (10 + t * (-15 + 6 * t));
            impactBlend = Mathf.Lerp(impactPhaseStart, slow ? 1 : 0, impactPhaseWeight);
            if (slow) impactShotElapsed += dt;
        }

        void SetImpactGrade(float weight)
        {
            if (impactGrade == null) return;
            impactGrade.weight = weight;
            impactGradeCamera.renderPostProcessing = weight > .001f;
        }

        void BeginImpactShot(ImpactTarget target, Vector3 point, Vector3 velocity)
        {
            impactShotTarget = target;
            impactPlaybackStarted = false;
            impactTargetPoint = point;
            impactPreview = impactRailFound = impactRailTried = impactRecovering = impactAnimating = false;
            impactPhaseStart = impactBlend;
            impactShotElapsed = impactPhaseProgress = 0;
            impactDirection = Vector3.ProjectOnPlane(velocity, Vector3.up).normalized;
            if (impactDirection.sqrMagnitude < .01f)
                impactDirection = Vector3.ProjectOnPlane(runner.Body.rotation * Vector3.forward, Vector3.up).normalized;
            if (impactDirection.sqrMagnitude < .01f) impactDirection = Vector3.forward;
        }

        void OnHeavyImpact(Collision collision)
        {
            if (!GamePreferences.Current.ImpactSlowMotion || StrengthMode || impactConfirmed ||
                Time.unscaledTime < impactCooldown || collision.contactCount == 0) return;

            Collider obstacle = collision.collider;
            Transform item = obstacle.transform;
            if (item.IsChildOf(runner.transform)) return;
            ContactPoint contact = collision.GetContact(0);
            foreach (ImpactTarget target in impactTargets)
            {
                if (target.Triggered || target.Root == null || !item.IsChildOf(target.Root)) continue;
                bool heavy = target.Breakable != null
                    ? target.Breakable.CanBreakAt(collision.relativeVelocity)
                    : Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal)) >= HeavyImpactSpeed;
                if (!heavy) return;

                ConfirmImpactShot(target, contact);
                return;
            }
        }

        void ConfirmImpactShot(ImpactTarget target, ContactPoint contact)
        {
            target.Triggered = true;
            if (impactShotTarget != target) BeginImpactShot(target, contact.point, -contact.normal);
            if (impactRecovering)
            {
                impactRecovering = impactAnimating = false;
                impactShotElapsed = impactPhaseProgress = 0;
            }
            impactTargetPoint = contact.point;
            impactConfirmed = true;
            impactConfirmedAt = impactStableSince = Time.unscaledTime;
            impactLastFracture = float.NegativeInfinity;
            if (!impactRailFound && GamePreferences.Current.ImpactSideRail) impactRailTried = false;
            ApplySimulationClock();
        }

        bool TryPredictImpact(out ImpactTarget prediction, out Vector3 point, out bool near, out bool cue)
        {
            prediction = null;
            point = default;
            near = cue = false;
            float clock = BaseSimulationSpeed;
            GamePreferences prefs = GamePreferences.Current;
            float lead = prefs.ImpactLead;
            // Integrate the easing to convert the requested real-time lead to simulation time.
            float ramp = prefs.ImpactAttack;
            float portion = Mathf.Min(1, lead / ramp);
            float easedSeconds = ramp * portion * portion * portion * (1 - .5f * portion) +
                Mathf.Max(0, lead - ramp);
            float cueLimit = (lead - easedSeconds * (1 - prefs.ImpactSpeed)) * clock;
            float limit = Mathf.Max(cueLimit, 1.15f * clock);
            float closest = limit;
            Rigidbody body = runner.Body;
            if (body.isKinematic || (RampMode && (!rampReleased || RampHit))) return false;

            Vector3 velocity = body.linearVelocity;
            Bounds car = RotateRampBounds(runner.ChaseBounds, body.rotation);
            Vector3 origin = body.position + car.center;
            bool grounded = runner.GroundedWheels > 0;
            if (grounded && !RampMode) velocity.y = 0;
            bool downhill = RampMode && origin.z < RampBottomZ && velocity.z > -1;
            float speed = velocity.magnitude;
            if (!downhill && speed < HeavyImpactSpeed) return false;

            Vector3 gravity = grounded ? Vector3.zero : Physics.gravity;
            var sweep = new Bounds(origin, Vector3.zero);
            sweep.Encapsulate(origin + velocity * limit + gravity * (.5f * limit * limit));
            if (gravity.y < 0 && velocity.y > 0)
            {
                float apex = Mathf.Min(limit, -velocity.y / gravity.y);
                sweep.Encapsulate(origin + velocity * apex + gravity * (.5f * apex * apex));
            }

            foreach (ImpactTarget target in impactTargets)
            {
                if (target.Triggered || target.Root == null ||
                    (target.Breakable != null && !target.Breakable.Intact)) continue;
                Bounds bounds = target.Bounds;
                Bounds expanded = bounds;
                expanded.Expand(car.size);

                float eta;
                Vector3 contact;
                if (downhill)
                {
                    if (!PredictDownhillImpact(origin, velocity, expanded, out eta, out contact)) continue;
                }
                else
                {
                    if (!sweep.Intersects(expanded)) continue;
                    if (grounded)
                    {
                        if (!expanded.IntersectRay(new Ray(origin, velocity / speed), out float distance)) continue;
                        eta = distance / speed;
                        contact = origin + velocity * eta;
                    }
                    else if (!SweepImpactPath(origin, velocity, gravity, expanded, closest, out eta, out contact))
                        continue;
                }
                if (eta >= closest) continue;
                closest = eta;
                prediction = target;
                point = bounds.ClosestPoint(contact);
            }
            if (prediction == null) return false;
            // Short cues use the actual runout velocity, after any bounce on the way down.
            cue = closest <= cueLimit && (!downhill || lead > .35f);
            near = cue || closest <= .24f * clock && !downhill;
            return true;
        }

        static bool SweepImpactPath(Vector3 origin, Vector3 velocity, Vector3 gravity,
            Bounds target, float seconds, out float eta, out Vector3 contact)
        {
            const int segments = 10;
            Vector3 previous = origin;
            for (int i = 1; i <= segments; i++)
            {
                float t = seconds * i / segments;
                Vector3 next = origin + velocity * t + gravity * (.5f * t * t);
                Vector3 delta = next - previous;
                float length = delta.magnitude;
                if (length > .001f && target.IntersectRay(new Ray(previous, delta / length), out float distance) &&
                    distance <= length)
                {
                    eta = seconds * (i - 1 + distance / length) / segments;
                    contact = previous + delta * (distance / length);
                    return true;
                }
                previous = next;
            }
            eta = 0;
            contact = default;
            return false;
        }

        static bool PredictDownhillImpact(Vector3 origin, Vector3 velocity, Bounds target,
            out float eta, out Vector3 contact)
        {
            float angle = Mathf.Asin(Mathf.Clamp01((RampBottomZ - origin.z) / RampRadius));
            float extra = Mathf.Max(0, RampBottomZ - origin.z - RampRadius * Mathf.Sin(RampEntryAngle * Mathf.Deg2Rad));
            float remaining = RampRadius * Mathf.Min(angle, RampEntryAngle * Mathf.Deg2Rad) +
                extra / Mathf.Cos(RampEntryAngle * Mathf.Deg2Rad);
            float speed = velocity.magnitude;
            float landingSpeed = Mathf.Sqrt(speed * speed + 2 * Physics.gravity.magnitude * Mathf.Max(0, origin.y - 1));
            if (landingSpeed < HeavyImpactSpeed)
            {
                eta = 0;
                contact = default;
                return false;
            }
            eta = 2 * remaining / (speed + landingSpeed) + Mathf.Max(0, target.min.z - RampBottomZ) / landingSpeed;
            contact = new Vector3(origin.x + velocity.x * eta, Mathf.Clamp(1, target.min.y, target.max.y), target.min.z);
            return contact.x >= target.min.x && contact.x <= target.max.x;
        }

        void ApplyImpactCamera()
        {
            float presentation = GamePreferences.Current.ImpactPresentation;
            if (!impactAnimating || presentation <= 0) return;
            if (!optionsOpen && !impactRecovering && !impactRailTried)
            {
                impactRailTried = true;
                FindImpactRail(impactTargetPoint);
            }
            if (!impactRailFound || (!impactDolly && impactRecovering)) return;

            if (!optionsOpen && !impactRecovering && impactConfirmed && (!ImpactPlaybackActive || impactPlayback.ContactShown))
            {
                Vector3 contactCorrection = Vector3.ClampMagnitude(impactTargetPoint - impactRailContact, 2.2f);
                impactFocus = Vector3.Lerp(impactFocus, ImpactFocusAt(impactRailContact) + contactCorrection,
                    1 - Mathf.Exp(-3 * ImpactFrameStep));
            }

            if (!impactDolly)
            {
                // Cut to the track, then ease the slide to nearly its full travel by the end of the hold.
                float travel = 4 * impactShotElapsed / impactRailDuration;
                float progress = 1 - (1 + travel) * Mathf.Exp(-travel);
                Vector3 eye = Vector3.Lerp(impactRailStart, impactRailEnd, progress * presentation);
                view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(impactFocus - eye));
                view.fieldOfView = impactShotFov;
                return;
            }

            Vector3 eyeTarget = impactRecovering ? view.transform.position :
                Vector3.Lerp(impactCameraStart.position, impactRailEnd, presentation);
            Quaternion rotationTarget = impactRecovering ? view.transform.rotation :
                Quaternion.Slerp(impactCameraStart.rotation, Quaternion.LookRotation(impactFocus - impactRailEnd), presentation);
            float lensTarget = impactRecovering ? view.fieldOfView :
                Mathf.Lerp(impactCameraStartFov, impactShotFov, presentation);
            view.transform.SetPositionAndRotation(Vector3.Lerp(impactCameraStart.position, eyeTarget, impactPhaseWeight),
                Quaternion.Slerp(impactCameraStart.rotation, rotationTarget, impactPhaseWeight));
            view.fieldOfView = Mathf.Lerp(impactCameraStartFov, lensTarget, impactPhaseWeight);
        }

        Vector3 ImpactFocusAt(Vector3 contact) => contact - impactDirection * .40f + Vector3.up * .72f;

        void FindImpactRail(Vector3 contact)
        {
            Vector3 incoming = -impactDirection;
            Vector3 focus = ImpactFocusAt(contact);
            Vector3 gameplayEye = impactCameraStart.position;
            Vector3 sightline = gameplayEye - focus;
            float size = Mathf.Clamp(runner.ChaseBounds.size.magnitude * 1.3f, 11, 24);
            size *= Mathf.Max(1, 1.3f / Mathf.Max(.45f, view.aspect));

            GamePreferences prefs = GamePreferences.Current;
            float approach = prefs.ImpactApproach;
            if (!prefs.ImpactSideRail)
            {
                if (sightline.sqrMagnitude < 1) return;
                Vector3 direction = sightline.normalized;
                float startDistance = Mathf.Lerp(sightline.magnitude, Mathf.Min(sightline.magnitude, size * 1.55f), approach);
                Vector3 start = focus + direction * startDistance;
                float minimumDistance = Mathf.Min(2.8f, startDistance * .8f);
                foreach (float endDistance in ImpactDollyEndDistances)
                {
                    float distance = startDistance * Mathf.LerpUnclamped(1, endDistance, approach);
                    Vector3 end = focus + direction * Mathf.Max(minimumDistance, distance);
                    if (TrySetImpactRail(gameplayEye, contact, focus, start, end, dolly: true))
                    {
                        // Widen the lens as the shot pushes in, with a little growth of the subject.
                        float endDistanceToFocus = Vector3.Distance(end, focus);
                        float subjectGrowth = Mathf.Lerp(1, 1.22f, Mathf.InverseLerp(startDistance,
                            startDistance * ImpactDollyClosestDistance, endDistanceToFocus));
                        float halfFov = impactShotFov * .5f * Mathf.Deg2Rad;
                        impactShotFov = Mathf.Min(94, 2 * Mathf.Atan(Mathf.Tan(halfFov) * startDistance /
                            (endDistanceToFocus * subjectGrowth)) * Mathf.Rad2Deg);
                        break;
                    }
                }
                return;
            }

            // Prefer a cut from the same side of the impact axis.
            float side = Vector3.Dot(sightline, Vector3.Cross(Vector3.up, incoming)) < 0 ? -1 : 1;
            for (int attempt = 0; attempt < 2; attempt++, side = -side)
            foreach (Vector2 railSize in ImpactRailSizes)
            foreach (float angle in ImpactRailAngles)
            {
                Vector3 outward = Quaternion.AngleAxis(angle * side, Vector3.up) * incoming;
                Vector3 tangent = Vector3.Cross(Vector3.up, outward) * side;
                float distance = size * railSize.x;
                float height = distance * .31f + railSize.y;
                Vector3 start = contact + outward * distance - tangent * (distance * .30f) + Vector3.up * height;
                Vector3 end = contact + outward * (distance * Mathf.LerpUnclamped(1, .74f, approach)) +
                    tangent * (distance * .32f) + Vector3.up * (height * Mathf.LerpUnclamped(1, .92f, approach));
                if (!TrySetImpactRail(gameplayEye, contact, focus, start, end, dolly: false)) continue;
                impactRailDuration = prefs.ImpactAttack + prefs.ImpactHold;
                return;
            }
        }

        bool TrySetImpactRail(Vector3 gameplayEye, Vector3 contact, Vector3 focus, Vector3 start, Vector3 end, bool dolly)
        {
            if (!ImpactShotVisible(start, focus) || !ImpactShotVisible(Vector3.Lerp(start, end, .5f), focus) ||
                !ImpactShotVisible(end, focus) || !ImpactCameraClear(start, end) ||
                (dolly && !ImpactCameraClear(gameplayEye, start))) return false;

            impactRailFound = true;
            impactDolly = dolly;
            impactFocus = focus;
            impactRailContact = contact;
            impactRailStart = start;
            impactRailEnd = end;
            impactShotFov = impactCameraStartFov;
            return true;
        }

        bool ImpactShotVisible(Vector3 eye, Vector3 focus)
        {
            int overlaps = Physics.OverlapSphereNonAlloc(eye, ImpactCameraRadius, impactCameraOverlaps,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (overlaps == impactCameraOverlaps.Length) return false;
            for (int i = 0; i < overlaps; i++)
                if (BlocksImpactCamera(impactCameraOverlaps[i])) return false;
            return ImpactCameraClear(eye, focus, .34f);
        }

        bool ImpactCameraClear(Vector3 from, Vector3 to, float endMargin = 0)
        {
            Vector3 delta = to - from;
            float length = delta.magnitude;
            if (length <= endMargin + .01f) return true;
            int hits = Physics.SphereCastNonAlloc(from, ImpactCameraRadius, delta / length,
                impactCameraHits, length - endMargin, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits == impactCameraHits.Length) return false;
            for (int i = 0; i < hits; i++)
                if (BlocksImpactCamera(impactCameraHits[i].collider) &&
                    (endMargin == 0 || !impactCameraHits[i].collider.transform.IsChildOf(runner.transform))) return false;
            return true;
        }

        static bool BlocksImpactCamera(Collider collider)
        {
            Rigidbody body = collider.attachedRigidbody;
            return body == null || body.isKinematic || body.mass >= SimulationScale.Active.Kilograms(18);
        }
    }

    // Simulated and displayed time use the same scaled clock, with the display cursor behind.
    sealed class ImpactPlayback
    {
        const int Capacity = 128;
        const int DrawBatchSize = 256;
        static readonly ProfilerMarker CaptureMarker = new("BrickShift.CaptureImpactPose");
        static readonly ProfilerMarker DrawMarker = new("BrickShift.DrawImpactPlayback");

        struct SamplePose
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public bool Visible;
        }

        sealed class Frame
        {
            public readonly SamplePose[] Poses;
            public double Time;
            public Bounds Car;
            public float Speed;
            public int GroundedWheels;

            public Frame(int count) => Poses = new SamplePose[count];
        }

        sealed class DrawGroup
        {
            public readonly Mesh Mesh;
            public readonly int Submesh;
            public readonly RenderParams Parameters;
            public readonly List<int> Sources = new();
            public Material InstancedMaterial;
            public Matrix4x4[] Matrices;

            public DrawGroup(Mesh mesh, int submesh, Material material, MeshRenderer renderer, Camera camera)
            {
                Mesh = mesh;
                Submesh = submesh;
                Parameters = new RenderParams(material)
                {
                    camera = camera,
                    layer = renderer.gameObject.layer,
                    renderingLayerMask = renderer.renderingLayerMask,
                    shadowCastingMode = renderer.shadowCastingMode,
                    receiveShadows = renderer.receiveShadows,
                    motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
                };
            }
        }

        readonly MeshRenderer[] renderers;
        readonly Transform[] sources;
        readonly Vector3[] scales;
        readonly List<DrawGroup> draws;
        readonly Frame[] frames = new Frame[Capacity];
        readonly (double Time, BrickAudio.Mix Mix)[] sounds = new (double, BrickAudio.Mix)[Capacity];
        int soundHead, soundCount;
        int first, count;
        double contact = double.PositiveInfinity;
        double cursor;

        Frame At(int offset) => frames[(first + offset) % Capacity];
        internal bool Active => count != 0;
        internal bool ContactShown => cursor >= contact;
        internal double Lead => Active ? At(count - 1).Time - cursor : 0;
        internal Bounds Car { get; private set; }
        internal float Speed { get; private set; }
        internal int GroundedWheels { get; private set; }

        internal ImpactPlayback(Camera camera, Transform wall, Transform car)
        {
            var found = new List<MeshRenderer>();
            found.AddRange(wall.GetComponentsInChildren<MeshRenderer>());
            found.AddRange(car.GetComponentsInChildren<MeshRenderer>());
            var byMesh = new Dictionary<(Mesh, int, Material, int, uint, ShadowCastingMode, bool), DrawGroup>();
            var valid = new List<MeshRenderer>(found.Count);
            foreach (MeshRenderer renderer in found)
            {
                if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                Material[] materials = renderer.sharedMaterials;
                int index = valid.Count;
                valid.Add(renderer);
                for (int submesh = 0; submesh < mesh.subMeshCount && submesh < materials.Length; submesh++)
                {
                    if (materials[submesh] == null) continue;
                    var key = (mesh, submesh, materials[submesh], renderer.gameObject.layer,
                        renderer.renderingLayerMask, renderer.shadowCastingMode, renderer.receiveShadows);
                    if (!byMesh.TryGetValue(key, out DrawGroup group))
                    {
                        group = new DrawGroup(mesh, submesh, materials[submesh], renderer, camera);
                        byMesh.Add(key, group);
                    }
                    group.Sources.Add(index);
                }
            }

            renderers = valid.ToArray();
            sources = new Transform[renderers.Length];
            scales = new Vector3[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                sources[i] = renderers[i].transform;
                scales[i] = sources[i].lossyScale;
            }
            for (int i = 0; i < frames.Length; i++) frames[i] = new Frame(sources.Length);
            draws = new List<DrawGroup>(byMesh.Values);
            foreach (DrawGroup group in draws)
            {
                Material material = group.Parameters.material;
                if (group.Sources.Count < 4 || !SystemInfo.supportsInstancing || material.renderQueue > 2500) continue;
                group.InstancedMaterial = new Material(material) { enableInstancing = true };
                group.Matrices = new Matrix4x4[group.Sources.Count];
            }
        }

        internal void Begin(double time, Bounds car, float speed, int groundedWheels)
        {
            cursor = time;
            contact = double.PositiveInfinity;
            Car = car;
            Speed = speed;
            GroundedWheels = groundedWheels;
            Capture(time, car, speed, groundedWheels);
            foreach (MeshRenderer renderer in renderers)
                if (renderer != null) renderer.forceRenderingOff = true;
        }

        internal void Capture(double time, Bounds car, float speed, int groundedWheels)
        {
            if (count != 0 && time <= At(count - 1).Time) return;
            using var scope = CaptureMarker.Auto();
            if (count == Capacity)
            {
                first = (first + 1) % Capacity;
                count--;
                cursor = System.Math.Max(cursor, At(0).Time);
            }
            Frame frame = At(count++);
            frame.Time = time;
            frame.Car = car;
            frame.Speed = speed;
            frame.GroundedWheels = groundedWheels;
            for (int i = 0; i < sources.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                ref SamplePose pose = ref frame.Poses[i];
                pose.Visible = renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy;
                if (pose.Visible) sources[i].GetPositionAndRotation(out pose.Position, out pose.Rotation);
            }
        }

        internal void MarkContact(double time) => contact = time;

        internal void DeferSound(BrickAudio.Hit hit)
        {
            double time = Time.timeAsDouble;
            int last = (soundHead + soundCount + Capacity - 1) % Capacity;
            if (soundCount == 0 || sounds[last].Time != time)
            {
                last = (last + 1) % Capacity;
                sounds[last] = (time, default);
                if (soundCount == Capacity) soundHead = (soundHead + 1) % Capacity;
                else soundCount++;
            }
            sounds[last].Mix.Add(hit);
        }

        void DrainSounds(double until)
        {
            while (soundCount > 0 && sounds[soundHead].Time <= until)
            {
                BrickAudio.Merge(sounds[soundHead].Mix);
                soundHead = (soundHead + 1) % Capacity;
                soundCount--;
            }
        }

        internal void Advance(double time, double reserve)
        {
            cursor = System.Math.Max(cursor, System.Math.Min(cursor + time, At(count - 1).Time - reserve));
            while (count > 2 && At(1).Time <= cursor)
            {
                first = (first + 1) % Capacity;
                count--;
            }
            Frame from = At(0), to = At(count > 1 ? 1 : 0);
            float blend = Blend(from, to);
            Car = new Bounds(Vector3.Lerp(from.Car.center, to.Car.center, blend),
                Vector3.Lerp(from.Car.size, to.Car.size, blend));
            Speed = Mathf.Lerp(from.Speed, to.Speed, blend);
            GroundedWheels = blend < .5f ? from.GroundedWheels : to.GroundedWheels;
            DrainSounds(cursor);
        }

        float Blend(Frame from, Frame to) =>
            to.Time > from.Time ? Mathf.Clamp01((float)((cursor - from.Time) / (to.Time - from.Time))) : 0;

        internal void Draw()
        {
            using var scope = DrawMarker.Auto();
            Frame from = At(0), to = At(count > 1 ? 1 : 0);
            float blend = Blend(from, to);
            foreach (DrawGroup group in draws)
            {
                RenderParams parameters = group.Parameters;
                if (group.InstancedMaterial != null) parameters.material = group.InstancedMaterial;
                int instances = 0;
                foreach (int index in group.Sources)
                {
                    ref SamplePose a = ref from.Poses[index];
                    ref SamplePose b = ref to.Poses[index];
                    if (blend >= 1 ? !b.Visible : !a.Visible) continue;
                    Matrix4x4 matrix = Matrix4x4.TRS(
                        b.Visible ? Vector3.Lerp(a.Position, b.Position, blend) : a.Position,
                        b.Visible ? Quaternion.Slerp(a.Rotation, b.Rotation, blend) : a.Rotation, scales[index]);
                    if (group.InstancedMaterial != null) group.Matrices[instances++] = matrix;
                    else Graphics.RenderMesh(parameters, group.Mesh, group.Submesh, matrix);
                }
                for (int start = 0; start < instances; start += DrawBatchSize)
                    Graphics.RenderMeshInstanced(parameters, group.Mesh, group.Submesh, group.Matrices,
                        Mathf.Min(DrawBatchSize, instances - start), start);
            }
        }

        internal void Stop(bool finishSounds)
        {
            if (Active)
            {
                foreach (MeshRenderer renderer in renderers)
                    if (renderer != null) renderer.forceRenderingOff = false;
                first = count = 0;
            }
            if (finishSounds) DrainSounds(double.PositiveInfinity);
            else soundCount = 0;
        }

        internal void Dispose()
        {
            Stop(false);
            foreach (DrawGroup group in draws)
                if (group.InstancedMaterial != null) Object.Destroy(group.InstancedMaterial);
        }
    }
}
