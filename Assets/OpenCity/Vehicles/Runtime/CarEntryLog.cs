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
        }
    }
}
