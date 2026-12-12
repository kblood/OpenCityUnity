using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The mid and far figures' per-frame work as Burst jobs (lane U7b follow-up): each walker's position between its two
    /// samples, its walk phase and pose, the view test and its matrix in parallel, then one counting sort into per-pose runs
    /// of matrices and part tints that <see cref="CrowdFar.DrawSorted"/> submits. The worker thread writes the walkers
    /// (<see cref="FigureWalker"/>) beside the director's own snapshot; the main thread schedules the jobs, places the near
    /// rigs while they run, and completes them before the draws. On the 3080 Ti box (Ryzen 7 5700G) the managed loop over
    /// 1860 walkers took 1.3 ms of HIGH's main thread.
    /// </summary>
    public sealed class CrowdFigureJobs : System.IDisposable
    {
        public struct FigureWalker
        {
            public double X, Y, Z, SX, SY, SZ, SampleStart, SampleDuration;
            /// <summary>Unity heading, radians about +y.</summary>
            public float Yaw;
            public float Speed;
            public int Slot, Band, Cast, HasSample;
        }

        public readonly int Capacity, Slots;
        public NativeArray<FigureWalker> Front, Back;
        /// <summary>Walkers the director drew as rigs this frame (1), by rank; only the first <see cref="ManagedEnd"/> are read.</summary>
        public NativeArray<byte> AsRig;
        public NativeArray<double> Phase;
        public NativeArray<float4> SlotTints;
        NativeArray<int> bucket, counts, offsets, setOf;
        NativeArray<float> cycle;
        NativeArray<float4x4> matrix, sorted;
        NativeArray<float4> sortedTints;
        NativeArray<float3> boundsMin, boundsMax;
        NativeArray<float4> planes;
        JobHandle handle;
        bool scheduled;
        int midPoses, farPoses, buckets;

        public int MidFirstBucket => 0;
        public int FarFirstBucket => CrowdFar.Sets * midPoses;
        public int MidCount { get; private set; }
        public int FarCount { get; private set; }

        public CrowdFigureJobs(int slots)
        {
            Slots = slots;
            Capacity = slots;
            Front = new NativeArray<FigureWalker>(Capacity, Allocator.Persistent);
            Back = new NativeArray<FigureWalker>(Capacity, Allocator.Persistent);
            AsRig = new NativeArray<byte>(Capacity, Allocator.Persistent);
            Phase = new NativeArray<double>(slots, Allocator.Persistent);
            SlotTints = new NativeArray<float4>(slots * CrowdFar.Parts, Allocator.Persistent);
            bucket = new NativeArray<int>(Capacity, Allocator.Persistent);
            matrix = new NativeArray<float4x4>(Capacity, Allocator.Persistent);
            sorted = new NativeArray<float4x4>(Capacity, Allocator.Persistent);
            sortedTints = new NativeArray<float4>(Capacity * CrowdFar.Parts, Allocator.Persistent);
            planes = new NativeArray<float4>(5, Allocator.Persistent);
            setOf = new NativeArray<int>(2 * CrowdRigs.Casts, Allocator.Persistent);
            cycle = new NativeArray<float>(2 * CrowdFar.Sets, Allocator.Persistent);
        }

        /// <summary>The figure kinds' sets, cycles and pose counts (once both are baked); <paramref name="mid"/> may be null.</summary>
        public void Configure(CrowdFar mid, CrowdFar far)
        {
            midPoses = mid != null && mid.Ready ? mid.Poses : 0;
            farPoses = far != null && far.Ready ? far.Poses : 0;
            buckets = CrowdFar.Sets * (midPoses + farPoses);
            counts = new NativeArray<int>(math.max(1, buckets), Allocator.Persistent);
            offsets = new NativeArray<int>(math.max(1, buckets), Allocator.Persistent);
            boundsMin = new NativeArray<float3>(math.max(1, buckets), Allocator.Persistent);
            boundsMax = new NativeArray<float3>(math.max(1, buckets), Allocator.Persistent);
            for (int b = 0; b < 2; b++)
            {
                var f = b == 0 ? mid : far;
                for (int c = 0; c < CrowdRigs.Casts; c++) setOf[b * CrowdRigs.Casts + c] = f != null ? f.SetOf(c) : CrowdFar.Sets - 1;
                for (int s = 0; s < CrowdFar.Sets; s++) cycle[b * CrowdFar.Sets + s] = f != null ? f.SetCycleMetres(s) : 1.4f;
            }
        }

        /// <summary>Swaps the worker's snapshot in (with the director's own walker arrays).</summary>
        public void Swap() => (Front, Back) = (Back, Front);

        public void Schedule(int count, int managedEnd, double now, float dt, double originX, double originZ, Plane[] view,
            float midReach, float farReach)
        {
            count = math.min(count, Capacity);
            bool cull = view != null;
            if (cull) for (int k = 0; k < 5; k++) planes[k] = new float4(view[k].normal, view[k].distance);
            var place = new PlaceJob
            {
                Walkers = Front, AsRig = AsRig, ManagedEnd = math.min(managedEnd, count), Now = now, Dt = dt, OriginX = originX,
                OriginZ = originZ, Phase = Phase, SetOf = setOf, Cycle = cycle, MidPoses = midPoses, FarPoses = farPoses,
                Cull = cull ? 1 : 0, Planes = planes, MidReach = midReach, FarReach = farReach, Bucket = bucket, Matrix = matrix,
            };
            var sort = new SortJob
            {
                Count = count, Walkers = Front, Bucket = bucket, Matrix = matrix, SlotTints = SlotTints, Buckets = buckets,
                Counts = counts, Offsets = offsets, BoundsMin = boundsMin, BoundsMax = boundsMax, Sorted = sorted, SortedTints = sortedTints,
            };
            handle = sort.Schedule(place.Schedule(count, 64));
            scheduled = true;
        }

        /// <summary>Waits for the jobs; the figures to draw per kind in <see cref="MidCount"/> and <see cref="FarCount"/>.</summary>
        public void Complete()
        {
            if (!scheduled) return;
            handle.Complete();
            scheduled = false;
            int mid = 0, far = 0;
            for (int b = 0; b < buckets; b++) { if (b < FarFirstBucket) mid += counts[b]; else far += counts[b]; }
            MidCount = mid;
            FarCount = far;
        }

        public void Draw(CrowdFar mid, CrowdFar far, int layer)
        {
            var m = sorted.Reinterpret<Matrix4x4>();
            var t = sortedTints.Reinterpret<Vector4>();
            if (mid != null && midPoses > 0) mid.DrawSorted(layer, m, t, counts, offsets, boundsMin, boundsMax, MidFirstBucket, 0, MidCount);
            if (far != null && farPoses > 0) far.DrawSorted(layer, m, t, counts, offsets, boundsMin, boundsMax, FarFirstBucket, MidCount, FarCount);
        }

        public void Dispose()
        {
            if (scheduled) { handle.Complete(); scheduled = false; }
            Dispose(ref Front); Dispose(ref Back); Dispose(ref AsRig); Dispose(ref Phase); Dispose(ref SlotTints);
            Dispose(ref bucket); Dispose(ref counts); Dispose(ref offsets); Dispose(ref setOf); Dispose(ref cycle);
            Dispose(ref matrix); Dispose(ref sorted); Dispose(ref sortedTints); Dispose(ref boundsMin); Dispose(ref boundsMax);
            Dispose(ref planes);
        }

        static void Dispose<T>(ref NativeArray<T> a) where T : struct { if (a.IsCreated) a.Dispose(); }

        /// <summary>Per walker: its bucket (kind, body set and pose; -1 when not a figure or out of view) and matrix.</summary>
        [BurstCompile]
        struct PlaceJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<FigureWalker> Walkers;
            [ReadOnly] public NativeArray<byte> AsRig;
            [ReadOnly] public NativeArray<int> SetOf;
            [ReadOnly] public NativeArray<float> Cycle;
            [ReadOnly] public NativeArray<float4> Planes;
            [NativeDisableParallelForRestriction] public NativeArray<double> Phase;
            [WriteOnly] public NativeArray<int> Bucket;
            [WriteOnly] public NativeArray<float4x4> Matrix;
            public int ManagedEnd, MidPoses, FarPoses, Cull;
            public double Now, OriginX, OriginZ;
            public float Dt, MidReach, FarReach;

            public void Execute(int i)
            {
                Bucket[i] = -1;
                var w = Walkers[i];
                if (i < ManagedEnd && AsRig[i] != 0) return;
                if (w.Band > 2) return;
                // The director's choice: the near band (no rig yet) and the mid band as mid figures, the far band as far ones.
                int kind = w.Band <= 1 && MidPoses > 0 ? 0 : 1;
                int poses = kind == 0 ? MidPoses : FarPoses;
                if (poses == 0) return;
                double rx = w.X, ry = w.Y, rz = w.Z;
                if (w.HasSample != 0)
                {
                    double t = w.SampleDuration > 0 ? (Now - w.SampleStart) / w.SampleDuration : 1;
                    if (double.IsNaN(t)) t = 1;
                    t = t < 0 ? 0 : t > 1 ? 1 : t;
                    rx = w.SX + (w.X - w.SX) * t;
                    ry = w.SY + (w.Y - w.SY) * t;
                    rz = w.SZ + (w.Z - w.SZ) * t;
                }
                var p = new float3((float)(-rx - OriginX), (float)ry, (float)(rz - OriginZ));
                int set = w.Cast >= 0 && w.Cast < CrowdRigs.Casts ? SetOf[kind * CrowdRigs.Casts + w.Cast] : CrowdFar.Sets - 1;
                bool moving = w.Speed > 0.15f;
                double phase = Phase[w.Slot];
                if (moving)
                {
                    phase += w.Speed * Dt / Cycle[kind * CrowdFar.Sets + set];
                    Phase[w.Slot] = phase;
                }
                if (Cull != 0)
                {
                    var c = new float4(p.x, p.y + 0.9f, p.z, 1f);
                    float r = -(1.2f + (kind == 0 ? MidReach : FarReach));
                    for (int k = 0; k < 5; k++) if (math.dot(Planes[k], c) < r) return;
                }
                int walkFrames = poses - 1, pose = walkFrames;
                if (moving)
                {
                    double f = phase - math.floor(phase);
                    pose = math.clamp((int)(f * walkFrames), 0, walkFrames - 1);
                }
                math.sincos(w.Yaw, out float s, out float co);
                Matrix[i] = new float4x4(new float4(co, 0f, -s, 0f), new float4(0f, 1f, 0f, 0f), new float4(s, 0f, co, 0f), new float4(p, 1f));
                Bucket[i] = (kind == 0 ? 0 : CrowdFar.Sets * MidPoses) + set * poses + pose;
            }
        }

        /// <summary>Counting sort of the placed figures into per-bucket runs (mid first, then far), with each run's bounds.</summary>
        [BurstCompile]
        struct SortJob : IJob
        {
            public int Count, Buckets;
            [ReadOnly] public NativeArray<FigureWalker> Walkers;
            [ReadOnly] public NativeArray<int> Bucket;
            [ReadOnly] public NativeArray<float4x4> Matrix;
            [ReadOnly] public NativeArray<float4> SlotTints;
            public NativeArray<int> Counts, Offsets;
            public NativeArray<float3> BoundsMin, BoundsMax;
            public NativeArray<float4x4> Sorted;
            public NativeArray<float4> SortedTints;

            public void Execute()
            {
                for (int b = 0; b < Buckets; b++)
                {
                    Counts[b] = 0;
                    BoundsMin[b] = new float3(float.MaxValue);
                    BoundsMax[b] = new float3(-float.MaxValue);
                }
                for (int i = 0; i < Count; i++) { int b = Bucket[i]; if (b >= 0) Counts[b]++; }
                int at = 0;
                for (int b = 0; b < Buckets; b++) { Offsets[b] = at; at += Counts[b]; Counts[b] = 0; }
                for (int i = 0; i < Count; i++)
                {
                    int b = Bucket[i];
                    if (b < 0) continue;
                    int o = Offsets[b] + Counts[b]++;
                    var m = Matrix[i];
                    Sorted[o] = m;
                    var p = m.c3.xyz;
                    BoundsMin[b] = math.min(BoundsMin[b], p);
                    BoundsMax[b] = math.max(BoundsMax[b], p);
                    int from = Walkers[i].Slot * CrowdFar.Parts, to = o * CrowdFar.Parts;
                    for (int k = 0; k < CrowdFar.Parts; k++) SortedTints[to + k] = SlotTints[from + k];
                }
            }
        }
    }
}
