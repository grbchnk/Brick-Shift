using System.Collections.Generic;
using UnityEngine;

namespace BrickShift
{
    sealed class TrackBreakable : MonoBehaviour
    {
        const int LargeStructure = 24;
        const int DebrisPerFrame = 32;
        const int BodiesPreparedPerFrame = 32;
        static int releaseFrame = -1, releasedThisFrame;
        static double releaseUntil;
        struct Piece
        {
            public Transform View;
            public float Mass;
            public float ReleaseDistance;
            public Rigidbody PreparedBody;
        }

        static readonly System.Comparison<Piece> NearestFirst = (a, b) => a.ReleaseDistance.CompareTo(b.ReleaseDistance);
        readonly List<Piece> pieces = new();
        float soundMassGrams;
        int preparedPieces;
        Rigidbody debrisTemplate;
        Vector3 impactPoint, impactVelocity;
        int nextPiece;
        bool fractured, pending, batch;

        internal TrackDebrisSleep DebrisSleep { get; set; }
        internal int PieceCount => pieces.Count;
        internal bool Intact => !fractured && !pending;
        bool Releasing => fractured && batch && nextPiece < PieceCount;
        internal bool HasPendingDebris => pending || Releasing;
        internal float LastReleaseTime { get; private set; } = float.NegativeInfinity;
        internal bool CanBreakAt(Vector3 velocity) => !fractured && velocity.sqrMagnitude >= 64;

        internal void Add(Transform piece, float grams)
        {
            soundMassGrams += grams;
            pieces.Add(new Piece { View = piece, Mass = SimulationScale.Active.Kilograms(grams) });
        }

        // Unity delivers collision messages to disabled behaviours. Keep the
        // frame callbacks off until a collision actually starts a release.
        void Awake() => enabled = false;

        internal void PrepareDebris()
        {
            if (!Intact || preparedPieces == PieceCount) return;

            // The dormant bodies have no colliders. The wall is still one compound until contact.
            if (debrisTemplate == null)
            {
                var holder = new GameObject("Debris body", typeof(Rigidbody), typeof(BrickImpactAudio));
                holder.SetActive(false);
                holder.transform.SetParent(transform, false);
                debrisTemplate = holder.GetComponent<Rigidbody>();
                ConfigureDebris(debrisTemplate, 1);
            }

            double until = Time.realtimeSinceStartupAsDouble + .0013;
            int end = Mathf.Min(PieceCount, preparedPieces + BodiesPreparedPerFrame);
            do
            {
                Piece piece = pieces[preparedPieces];
                piece.PreparedBody = Instantiate(debrisTemplate, transform);
                piece.PreparedBody.mass = piece.Mass;
                pieces[preparedPieces++] = piece;
            }
            while (preparedPieces < end && Time.realtimeSinceStartupAsDouble < until);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (pending || collision.rigidbody == null || collision.contactCount == 0 || !CanBreakAt(collision.relativeVelocity))
                return;

            ContactPoint contact = collision.GetContact(0);
            impactPoint = contact.point;
            impactVelocity = contact.normal * Mathf.Min(70, collision.relativeVelocity.magnitude * .55f);
            pending = true;
            enabled = true;
        }

        void FixedUpdate()
        {
            if (!pending) return;
            pending = false;
            fractured = true;
            // This obstacle has no fastener graph. Estimate breaks from released pieces.
            BrickAudio.Break(Mathf.Max(1, PieceCount - 1), soundMassGrams);
            batch = GamePreferences.Current.BatchImpactDebris && PieceCount >= LargeStructure;
            if (batch)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    Piece piece = pieces[i];
                    piece.ReleaseDistance = (piece.View.position - impactPoint).sqrMagnitude;
                    pieces[i] = piece;
                }
                pieces.Sort(NearestFirst);
                ReleaseBatch();
                return;
            }
            foreach (var piece in pieces)
                Release(piece);
            enabled = false;
        }

        void Update()
        {
            if (Releasing && Time.timeScale > 0) ReleaseBatch();
        }

        void ReleaseBatch()
        {
            if (releaseFrame != Time.frameCount)
            {
                releaseFrame = Time.frameCount;
                releasedThisFrame = 0;
                releaseUntil = Time.realtimeSinceStartupAsDouble + .0016;
            }
            while (nextPiece < PieceCount && releasedThisFrame < DebrisPerFrame &&
                (releasedThisFrame == 0 || Time.realtimeSinceStartupAsDouble < releaseUntil))
            {
                Release(pieces[nextPiece++]);
                releasedThisFrame++;
            }
            if (nextPiece == PieceCount) enabled = false;
        }

        void Release(Piece piece)
        {
            Vector3 position = piece.View.position;
            Vector3 away = position - impactPoint;
            Vector3 direction = away.normalized;
            float strength = 1 / (1 + away.magnitude * .24f);
            Rigidbody body = piece.PreparedBody;
            if (body != null)
            {
                body.transform.SetPositionAndRotation(position, piece.View.rotation);
                // Keep the collider and renderer together and preserve their world pose.
                piece.View.SetParent(body.transform, true);
                body.gameObject.SetActive(true);
            }
            else
            {
                body = piece.View.gameObject.AddComponent<Rigidbody>();
                ConfigureDebris(body, piece.Mass);
                body.gameObject.AddComponent<BrickImpactAudio>();
            }
            body.linearVelocity = (impactVelocity + direction * 11 + Vector3.up * 6) * strength;
            body.angularVelocity = Vector3.Cross(direction, impactVelocity) * .19f * strength;
            DebrisSleep?.Add(body, piece.View.GetComponent<BoxCollider>());
            LastReleaseTime = Time.time;
        }

        static void ConfigureDebris(Rigidbody body, float mass)
        {
            body.mass = mass;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }
    }
}
