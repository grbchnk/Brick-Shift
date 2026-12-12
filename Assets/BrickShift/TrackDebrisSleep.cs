using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace BrickShift
{
    // Loose props and scripted debris use the sleep policy. Small graph fragments
    // on the track also share a body budget.
    sealed class TrackDebrisSleep
    {
        internal const int MaximumDebrisBodies = 128;
        const float SamplePeriod = .1f;
        const float StillTime = .8f;
        const float NearDistance = 25;
        const float PositionTolerance = .035f;
        const float RotationToleranceDot = .99965f; // About 3 degrees of rotation.
        static readonly ProfilerMarker SampleMarker = new("BrickShift.SampleTrackDebris");

        struct Piece
        {
            public Rigidbody Body;
            public BoxCollider Shape;
            public BoxCollider[] CompoundShapes;
            public Vector3 Position;
            public Quaternion Rotation;
            public float StillSince;
        }

        readonly List<Piece> pieces = new();
        readonly List<Piece> debris = new();
        readonly Collider[] supports = new Collider[16];
        float nextSample;
        float modeChangedAt;
        DebrisSleepMode lastMode = DebrisSleepMode.Standard;

        internal void Add(Rigidbody body, BoxCollider shape)
        {
            if (shape == null) return;
            pieces.Add(new Piece
            {
                Body = body,
                Shape = shape,
                Position = body.position,
                Rotation = body.rotation,
                StillSince = Time.fixedTime
            });
        }

        internal void AddDebris(Rigidbody body)
        {
            ForgetDebris(body);
            for (int i = debris.Count - 1; i >= 0; i--)
                if (!IsActive(debris[i].Body))
                    debris.RemoveAt(i);
            if (debris.Count == MaximumDebrisBodies)
            {
                int oldest = debris.FindIndex(piece => piece.Body.IsSleeping());
                if (oldest < 0) oldest = 0;
                GameObject retired = debris[oldest].Body.gameObject;
                debris.RemoveAt(oldest);
                // Remove the shapes now, even when multiple physics steps run this frame.
                retired.SetActive(false);
                Object.Destroy(retired);
            }
            debris.Add(new Piece
            {
                Body = body,
                CompoundShapes = body.GetComponentsInChildren<BoxCollider>(),
                Position = body.position,
                Rotation = body.rotation,
                StillSince = Time.fixedTime
            });
        }

        internal void ForgetDebris(Rigidbody body)
        {
            int index = debris.FindIndex(piece => piece.Body == body);
            if (index >= 0) debris.RemoveAt(index);
        }

        static bool IsActive(Rigidbody body) => body != null && body.gameObject.activeInHierarchy;

        internal void Clear()
        {
            pieces.Clear();
            debris.Clear();
            nextSample = 0;
            modeChangedAt = 0;
        }

        internal void Tick(Rigidbody player, Camera camera)
        {
            float now = Time.fixedTime;
            var mode = (DebrisSleepMode)GamePreferences.Current.DebrisSleep;
            if (mode != lastMode)
            {
                lastMode = mode;
                modeChangedAt = now;
            }
            if (mode == DebrisSleepMode.Native) return;
            if ((pieces.Count == 0 && debris.Count == 0) || now < nextSample) return;
            nextSample = now + SamplePeriod;
            Vector3 down = Physics.gravity.normalized;
            if (down == Vector3.zero) return;
            Vector3 playerPosition = player.position, cameraPosition = camera.transform.position;
            float requiredStillTime = mode == DebrisSleepMode.Earlier ? .4f : StillTime;
            using var scope = SampleMarker.Auto();
            Sample(pieces, now, requiredStillTime, down, playerPosition, cameraPosition);
            Sample(debris, now, requiredStillTime, down, playerPosition, cameraPosition);
        }

        void Sample(List<Piece> pieces, float now, float requiredStillTime, Vector3 down,
            Vector3 playerPosition, Vector3 cameraPosition)
        {
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                Piece piece = pieces[i];
                Rigidbody body = piece.Body;
                if (!IsActive(body))
                {
                    pieces.RemoveAt(i);
                    continue;
                }

                if (body.IsSleeping())
                {
                    piece.StillSince = float.PositiveInfinity;
                    pieces[i] = piece;
                    continue;
                }

                Vector3 position = body.position;
                Quaternion rotation = body.rotation;
                if ((position - playerPosition).sqrMagnitude < NearDistance * NearDistance ||
                    (position - cameraPosition).sqrMagnitude < NearDistance * NearDistance ||
                    (position - piece.Position).sqrMagnitude > PositionTolerance * PositionTolerance ||
                    Mathf.Abs(Quaternion.Dot(piece.Rotation, rotation)) < RotationToleranceDot ||
                    body.linearVelocity.sqrMagnitude > .5f * .5f ||
                    body.angularVelocity.sqrMagnitude > 1 ||
                    float.IsPositiveInfinity(piece.StillSince))
                {
                    piece.Position = position;
                    piece.Rotation = rotation;
                    piece.StillSince = now;
                    pieces[i] = piece;
                    continue;
                }

                if (now - Mathf.Max(piece.StillSince, modeChangedAt) >= requiredStillTime &&
                    IsSupported(piece, down))
                {
                    body.Sleep();
                    piece.StillSince = float.PositiveInfinity;
                    pieces[i] = piece;
                }
            }
        }

        bool IsSupported(Piece piece, Vector3 down)
        {
            if (piece.CompoundShapes == null) return IsSupported(piece.Body, piece.Shape, down);
            foreach (BoxCollider shape in piece.CompoundShapes)
                if (IsSupported(piece.Body, shape, down)) return true;
            return false;
        }

        bool IsSupported(Rigidbody body, BoxCollider shape, Vector3 down)
        {
            if (!body.useGravity || shape == null || !shape.enabled) return false;
            // Test a slight shift along gravity. Unlike a sweep, this also
            // recognizes a resting contact whose boxes already overlap.
            Transform view = shape.transform;
            Quaternion delta = body.rotation * Quaternion.Inverse(body.transform.rotation);
            Vector3 position = body.position + delta * (view.position - body.transform.position) +
                down * shape.contactOffset * 2;
            Quaternion rotation = delta * view.rotation;
            Vector3 scale = shape.transform.lossyScale;
            Vector3 center = position + rotation * Vector3.Scale(shape.center, scale);
            Vector3 half = Vector3.Scale(shape.size, scale) * .5f;
            int count = Physics.OverlapBoxNonAlloc(center, half, supports, rotation,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
            bool supported = false;
            for (int i = 0; i < count; i++)
            {
                Collider other = supports[i];
                supports[i] = null;
                if (supported || other == shape || Physics.GetIgnoreLayerCollision(shape.gameObject.layer, other.gameObject.layer) ||
                    Physics.GetIgnoreCollision(shape, other)) continue;
                Rigidbody support = other.attachedRigidbody;
                if (support == body || (support != null && !support.IsSleeping() &&
                    (support.linearVelocity.sqrMagnitude >= .25f || support.angularVelocity.sqrMagnitude >= 1)))
                    continue;
                supported = Physics.ComputePenetration(shape, position, rotation, other,
                    other.transform.position, other.transform.rotation, out Vector3 normal, out _) &&
                    Vector3.Dot(normal, -down) >= .6f;
            }
            return supported;
        }
    }
}
