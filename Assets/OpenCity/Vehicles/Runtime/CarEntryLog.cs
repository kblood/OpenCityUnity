using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e: what one entry and exit measured (CarEntry fills it; the car-entry smoke and the PlayMode tests read it).
    /// Distances in metres, angles in degrees, clip times in clip seconds, real times in game seconds. -1: not measured.
    /// </summary>
    public sealed class CarEntryLog
    {
        public struct ClipEventLog
        {
            public string Name;
            public float T, Real;
        }

        public sealed class ClipLog
        {
            public string Take = "", Kind = "", Seat = "", Door = "";
            public float RealStart, RealSeconds = -1f;
            /// <summary>The Animator's state time minus the code clock on the first frame (the clock is then aligned to it).</summary>
            public float StartOffsetS;
            /// <summary>The largest |Animator state time - code clock| after that (clip seconds).</summary>
            public float DesyncMaxS;
            public float DoorMaxDeg;
            /// <summary>Enter only: the hips bone from the claimed seat's anchor once the idle blend is done.</summary>
            public float SeatErrM = -1f;
            /// <summary>Exit only: from the clip's last root to where the capsule was stood.</summary>
            public float HandBackErrM = -1f;
            /// <summary>Enter only: the actual root minus the take's start root (car frame, Unity axes), eased out.</summary>
            public Vector3 StartErr;
            public float StartErrYawDeg;
            public bool Done;
            public readonly List<ClipEventLog> Events = new List<ClipEventLog>();
            public readonly CarOverlapProbe.Result Overlap = new CarOverlapProbe.Result();
        }

        public string CarId = "", EnterSeat = "", ClaimSeat = "", EnterDoor = "", ExitSeat = "", ExitDoor = "";
        public float ApproachSeconds = -1f, ApproachEndErrM = -1f, ApproachEndYawErrDeg;
        public bool ApproachTimedOut, ApproachSkipped;
        public ClipLog Enter, Exit;
        /// <summary>Game seconds the hand-over blends took (-1 until one finished): to the chase camera at the F press, to the
        /// follow camera at the exit F press, and back onto the standing player at hand-back.</summary>
        public float EnterBlendS = -1f, ExitBlendS = -1f, HandBackBlendS = -1f;
        public float CameraMaxStepDeg;
        public string ProbeFit = "";
        public readonly List<string> Messages = new List<string>();

        /// <summary>One hand's hold on one thing during one kind of take, over the frames where it should be firmly on it.</summary>
        public sealed class HandLog
        {
            public string Clip = "", Hand = "", Contact = "";
            public int Frames, OutOfReach;
            /// <summary>The wrist from its target: the worst and the clip time of it, and the sum for the mean.</summary>
            public float MaxErrM, MaxErrT, SumErrM;
            /// <summary>The palm (middle knuckle) from the car's own handle point or wheel rim (-1: nothing to measure against).</summary>
            public float MaxPalmM = -1f;
        }
        public readonly List<HandLog> Hands = new List<HandLog>();
        /// <summary>The two arms' solve time (ms): frames, sum and worst.</summary>
        public int HandIkFrames;
        public double HandIkMs, HandIkMaxMs;

        public void AddHandIk(double ms)
        {
            HandIkFrames++;
            HandIkMs += ms;
            if (ms > HandIkMaxMs) HandIkMaxMs = ms;
        }

        public void AddHand(string clip, string hand, string contact, float t, float errM, bool outOfReach, float palmM)
        {
            HandLog log = null;
            foreach (var h in Hands) if (h.Clip == clip && h.Hand == hand && h.Contact == contact) { log = h; break; }
            if (log == null) Hands.Add(log = new HandLog { Clip = clip, Hand = hand, Contact = contact });
            log.Frames++;
            log.SumErrM += errM;
            if (outOfReach) log.OutOfReach++;
            if (errM > log.MaxErrM) { log.MaxErrM = errM; log.MaxErrT = t; }
            if (palmM > log.MaxPalmM) log.MaxPalmM = palmM;
        }

        /// <summary>The worst wrist error of any hold (m).</summary>
        public float HandMaxErrM { get { float m = 0f; foreach (var h in Hands) m = System.Math.Max(m, h.MaxErrM); return m; } }

        /// <summary>A new entry starts: everything from the last one is forgotten.</summary>
        public void Begin(string carId)
        {
            CarId = carId ?? "";
            EnterSeat = ClaimSeat = EnterDoor = ExitSeat = ExitDoor = "";
            ApproachSeconds = ApproachEndErrM = -1f;
            ApproachEndYawErrDeg = 0f;
            ApproachTimedOut = ApproachSkipped = false;
            Enter = Exit = null;
            EnterBlendS = ExitBlendS = HandBackBlendS = -1f;
            CameraMaxStepDeg = 0f;
            ProbeFit = "";
            Messages.Clear();
            Hands.Clear();
            HandIkFrames = 0;
            HandIkMs = HandIkMaxMs = 0;
        }
    }
}
