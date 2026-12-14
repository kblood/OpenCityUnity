using System;
using System.Collections.Generic;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>The rider's state as the two-wheel core reports it (mirrors GameSystems.TwoWheel.RiderState).</summary>
    public enum RiderState { Riding, FootDown, Wheelie, Stoppie, Crashed }

    /// <summary>
    /// What the rider needs from the bike each frame (the caller fills it from the core's TwoWheelOutput). Lean and steer are
    /// positive to the left, pitch positive nose-up, angles in radians. The bike's own transforms (the visual root, already
    /// leaned and pitched, and its hard points) are read directly; these numbers drive the cues (body lean, ankling, arms).
    /// </summary>
    [Serializable]
    public struct BikeRiderInput
    {
        public float SpeedMps;
        public float LeanRad;
        public float SteerRad;
        public float PitchRad;
        /// <summary>Radians added about local +X to the imported crank rest. Positive moves the top of the crank forward.
        /// The posed right pedal controls ankle pitch when available.</summary>
        public float CrankRad;
        public float CadenceRpm;
        public float Throttle;
        public float Brake;
        public RiderState State;

        public static BikeRiderInput Parked => new BikeRiderInput { State = RiderState.FootDown };
    }

    /// <summary>
    /// The parts of a shared two-wheel spec (Resources/TwoWheelData/ID.json, "opencity-unity.two-wheel.v1") the rider and the
    /// pose preview read: the rider block, the hard points and the frame geometry. Positions are in the spec's "unity-model"
    /// frame (+x right, +y up, +z forward, metres, origin on the ground midway between the contact points).
    /// </summary>
    public sealed class BikeSpec
    {
        internal const float RightCrankRestRad = (90f + 28f) * Mathf.Deg2Rad;
        public string Id, Name, Class;
        public bool IsBicycle => Class == "bicycle";

        // Rider block.
        public string Pose = "pedal";
        public float TorsoLeanRad = 0.3f, FootDownLeanRad = 0.08f;
        public bool FootDownLeft = true, MountLeft = true;
        public Vector3 Entry = new Vector3(-0.8f, 0f, -0.2f);
        public bool Pedals => Pose == "pedal";

        // Hard points (model frame). FootL/FootR are null on a bicycle: there they are the pedal spindles under the Crank.
        public Vector3 Seat, GripL, GripR, FootDownL;
        public Vector3? FootL, FootR;
        public readonly Dictionary<string, Vector3> Points = new Dictionary<string, Vector3>();

        // Geometry in the model frame.
        public float Wheelbase, WheelRadiusF, WheelRadiusR, TyreWidthF = 0.04f, TyreWidthR = 0.04f, CrankLength = 0.17f, PedalSpindleX = 0.155f;
        public Vector3 FrontAxle, RearAxle, HeadTubeBottom, HeadTubeTop, StemTop, BottomBracket, SaddleTop, SwingarmPivot, SteeringAxisDir = Vector3.up;
        public float MaxLeanRad = 0.7f, CadenceRpm = 80f;
        public Color Paint = new Color(0.37f, 0.5f, 0.39f), Accent = new Color(0.91f, 0.89f, 0.84f);

        public static BikeSpec Load(string id)
        {
            var text = Resources.Load<TextAsset>("TwoWheelData/" + id);
            if (text == null) throw new ArgumentException($"no Resources/TwoWheelData/{id}.json");
            return Parse(text.text);
        }

        public static BikeSpec Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "spec");
            var s = new BikeSpec
            {
                Id = Jn.Str(root, "id"),
                Name = Jn.OptStr(root, "name") ?? Jn.Str(root, "id"),
                Class = Jn.OptStr(root, "class") ?? "bicycle",
            };
            var g = Jn.Obj(root, "geometry");
            s.Wheelbase = (float)Jn.Num(g, "wheelbaseM");
            s.WheelRadiusF = (float)Jn.Num(g, "wheelRadiusFM");
            s.WheelRadiusR = (float)Jn.Num(g, "wheelRadiusRM");
            s.TyreWidthF = (float)Jn.Num(g, "tyreWidthFM", Jn.Num(g, "tyreWidthM", 0.04));
            s.TyreWidthR = (float)Jn.Num(g, "tyreWidthRM", Jn.Num(g, "tyreWidthM", 0.04));
            s.FrontAxle = V(g, "frontAxle");
            s.RearAxle = V(g, "rearAxle");
            s.HeadTubeBottom = V(g, "headTubeBottom");
            s.HeadTubeTop = V(g, "headTubeTop");
            s.StemTop = Jn.Opt(g, "stemTop") != null ? V(g, "stemTop") : Jn.Opt(g, "topYoke") != null ? V(g, "topYoke") : s.HeadTubeTop;
            s.SteeringAxisDir = Jn.Opt(g, "steeringAxisDir") != null ? V(g, "steeringAxisDir").normalized : (s.HeadTubeTop - s.HeadTubeBottom).normalized;
            s.BottomBracket = Jn.Opt(g, "bottomBracket") != null ? V(g, "bottomBracket") : new Vector3(0f, 0.3f, 0f);
            s.SwingarmPivot = Jn.Opt(g, "swingarmPivot") != null ? V(g, "swingarmPivot") : s.BottomBracket;
            s.CrankLength = (float)Jn.Num(g, "crankLengthM", 0.17);
            s.PedalSpindleX = (float)Jn.Num(g, "pedalSpindleX", 0.155);
            s.SaddleTop = Jn.Opt(g, "saddleTop") != null ? V(g, "saddleTop") : Jn.Opt(g, "seatTop") != null ? V(g, "seatTop") : Vector3.zero;

            var hp = Jn.Obj(root, "hardPoints");
            foreach (var kv in hp)
                if (kv.Value is List<object>) s.Points[kv.Key] = V(hp, kv.Key);
            s.Seat = s.Points["seat"];
            s.GripL = s.Points["gripL"];
            s.GripR = s.Points["gripR"];
            s.FootDownL = s.Points["footDownL"];
            if (s.Points.TryGetValue("footL", out var fl)) s.FootL = fl;
            if (s.Points.TryGetValue("footR", out var fr)) s.FootR = fr;
            if (s.SaddleTop == Vector3.zero) s.SaddleTop = s.Seat;

            var r = Jn.Obj(root, "rider");
            s.Pose = Jn.OptStr(r, "pose") ?? (s.IsBicycle ? "pedal" : "straddle");
            s.TorsoLeanRad = (float)Jn.Num(r, "torsoLeanRad", s.TorsoLeanRad);
            s.FootDownLeanRad = (float)Jn.Num(r, "footDownLeanRad", s.FootDownLeanRad);
            s.FootDownLeft = (Jn.OptStr(r, "footDownSide") ?? "left") != "right";
            s.MountLeft = (Jn.OptStr(r, "mountSide") ?? "left") != "right";
            if (Jn.Opt(r, "entry") != null) s.Entry = V(r, "entry");

            if (Jn.Opt(root, "dynamics") is Dictionary<string, object> dyn)
            {
                s.MaxLeanRad = (float)Jn.Num(dyn, "maxLeanRad", s.MaxLeanRad);
                s.CadenceRpm = (float)Jn.Num(dyn, "cadenceRpm", s.CadenceRpm);
            }
            if (Jn.Opt(root, "paint") is Dictionary<string, object> paint)
            {
                if (ColorUtility.TryParseHtmlString(Jn.OptStr(paint, "default") ?? "", out var c)) s.Paint = c;
                if (ColorUtility.TryParseHtmlString(Jn.OptStr(paint, "accent") ?? "", out var a)) s.Accent = a;
            }
            return s;
        }

        static Vector3 V(Dictionary<string, object> d, string key)
        {
            var n = Jn.Nums(Jn.Get(d, key), key);
            if (n.Length != 3) throw new FormatException($"{key} is not a 3-vector");
            return new Vector3((float)n[0], (float)n[1], (float)n[2]);
        }
    }
}
