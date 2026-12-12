using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace BrickShift
{
    // Sleep is reversible. Keep every body and its collision shapes until the run is reset.
    sealed class TrackDebrisSleep
    {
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
            public BoxCollider[] Compound;
            public List<int> Parts;
            public Collider[][] Shapes;
            public float Radius;
            public Vector3 Position;
            public Quaternion Rotation;
            public float StillSince;
        }

        readonly List<Piece> pieces = new(256);
        readonly Dictionary<Rigidbody, int> graphIndices = new();
        Collider[] supports = new Collider[16];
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
                Position = body.worldCenterOfMass,
                Rotation = body.rotation,
                StillSince = Time.fixedTime
            });
        }

        internal void AddBlock(Rigidbody body)
        {
            BoxCollider[] shapes = body.GetComponentsInChildren<BoxCollider>();
            if (shapes.Length == 0) return;
            Bounds bounds = shapes[0].bounds;
            for (int i = 1; i < shapes.Length; i++) bounds.Encapsulate(shapes[i].bounds);
            pieces.Add(new Piece
            {
                Body = body, Compound = shapes, Radius = bounds.extents.magnitude,
                Position = body.worldCenterOfMass, Rotation = body.rotation, StillSince = Time.fixedTime
            });
        }

        // The fragment owns the part list. Its membership is immutable until the next split.
        internal void TrackFragment(Rigidbody body, List<int> parts, Collider[][] shapes, float radius)
        {
            if (!graphIndices.TryGetValue(body, out int index))
            {
                index = pieces.Count;
                graphIndices.Add(body, index);
                pieces.Add(default);
            }
            pieces[index] = new Piece
            {
                Body = body, Parts = parts, Shapes = shapes, Radius = radius,
                Position = body.worldCenterOfMass, Rotation = body.rotation, StillSince = Time.fixedTime
            };
        }

        internal void ForgetFragment(Rigidbody body)
        {
            if (graphIndices.TryGetValue(body, out int index)) Remove(index);
        }

        void Remove(int index)
        {
            if (pieces[index].Parts != null) graphIndices.Remove(pieces[index].Body);
            int last = pieces.Count - 1;
            if (index != last)
            {
                Piece moved = pieces[last];
                pieces[index] = moved;
                if (moved.Parts != null) graphIndices[moved.Body] = index;
            }
            pieces.RemoveAt(last);
        }

        static bool IsActive(Rigidbody body) => body != null && body.gameObject.activeInHierarchy;

        internal void Clear()
        {
            pieces.Clear();
            graphIndices.Clear();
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
            if (pieces.Count == 0 || now < nextSample) return;
            nextSample = now + SamplePeriod;
            if (mode == DebrisSleepMode.Native)
            {
                // A restart in place can discard a car while the rest of the track survives.
                for (int i = pieces.Count - 1; i >= 0; i--)
                    if (!IsActive(pieces[i].Body)) Remove(i);
                return;
            }
            Vector3 down = Physics.gravity.normalized;
            if (down == Vector3.zero) return;
            Vector3 playerPosition = player.position, cameraPosition = camera.transform.position;
            float requiredStillTime = mode == DebrisSleepMode.Earlier ? .4f : StillTime;
            using var scope = SampleMarker.Auto();
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                Piece piece = pieces[i];
                Rigidbody body = piece.Body;
                if (!IsActive(body))
                {
                    Remove(i);
                    continue;
                }

                if (body.IsSleeping())
                {
                    if (float.IsPositiveInfinity(piece.StillSince)) continue;
                    piece.StillSince = float.PositiveInfinity;
                    pieces[i] = piece;
                    continue;
                }

                Vector3 position = body.worldCenterOfMass;
                Quaternion rotation = body.rotation;
                float near = NearDistance + piece.Radius;
                // Bound travel of the outer bricks as well as motion at the mass centre.
                float dot = Mathf.Abs(Quaternion.Dot(piece.Rotation, rotation));
                if ((position - playerPosition).sqrMagnitude < near * near ||
                    (position - cameraPosition).sqrMagnitude < near * near ||
                    (position - piece.Position).sqrMagnitude > PositionTolerance * PositionTolerance ||
                    dot < RotationToleranceDot ||
                    4 * (1 - dot * dot) * piece.Radius * piece.Radius > PositionTolerance * PositionTolerance ||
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
            if (piece.Compound != null)
            {
                foreach (BoxCollider shape in piece.Compound)
                    if (IsSupported(piece.Body, shape, down)) return true;
                return false;
            }
            if (piece.Parts == null) return IsSupported(piece.Body, piece.Shape, down);
            foreach (int index in piece.Parts)
            foreach (Collider shape in piece.Shapes[index])
                if (shape is BoxCollider box && IsSupported(piece.Body, box, down)) return true;
            return false;
        }

        bool IsSupported(Rigidbody body, BoxCollider shape, Vector3 down)
        {
            if (!body.useGravity || shape == null || !shape.enabled || shape.isTrigger || shape.attachedRigidbody != body) return false;
            // Test a slight shift along gravity. Unlike a sweep, this also
            // recognizes a resting contact whose boxes already overlap.
            Transform view = shape.transform;
            Quaternion delta = body.rotation * Quaternion.Inverse(body.transform.rotation);
            Vector3 position = body.position + delta * (view.position - body.transform.position) +
                down * shape.contactOffset * 2;
            Quaternion rotation = delta * view.rotation;
            Vector3 scale = view.lossyScale;
            Vector3 center = position + rotation * Vector3.Scale(shape.center, scale);
            Vector3 half = Vector3.Scale(shape.size, scale) * .5f;
            half = new Vector3(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z));
            int count;
            while ((count = Physics.OverlapBoxNonAlloc(center, half, supports, rotation,
                Physics.AllLayers, QueryTriggerInteraction.Ignore)) == supports.Length)
                supports = new Collider[supports.Length * 2];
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
