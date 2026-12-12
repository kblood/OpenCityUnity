using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>
    /// A proxy two-wheeler built from a shared spec for the rider's tests and the pose smoke: primitive tubes, wheels, saddle
    /// or seat and tank, with the spec's node hierarchy and real hard-point transforms (HP_Seat, HP_Grip_L/R under the
    /// Handlebar, HP_Foot_L/R under the pedals or on the body as pegs, HP_FootDown_L) and a crank that turns. <see cref="SetPose"/>
    /// follows the two-wheel core's conventions (TwoWheelRig.ModelPose and NodePose): lean positive left about the model's
    /// forward, pitch positive nose-up about the contact patch on the ground, steer positive left about Steer_F's local Y, the
    /// crank positive about local X (the top of the crank going forward), the pedals counter-rotating to stay level. Everything
    /// is on the Vehicle layer with no colliders.
    /// </summary>
    public sealed class StubBike : MonoBehaviour
    {
        public BikeSpec Spec { get; private set; }
        public Transform SteerF, Handlebar, Crank, PedalL, PedalR, WheelF, WheelR, Swingarm;
        Quaternion steerRest = Quaternion.identity, crankRest = Quaternion.identity, pedalLRest = Quaternion.identity, pedalRRest = Quaternion.identity;
        Quaternion wheelFRest = Quaternion.identity, wheelRRest = Quaternion.identity;
        float spinF, spinR;
        readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        public Vector3 GroundPosition { get; private set; }
        public float YawDeg { get; private set; }
        public float LeanRad { get; private set; }
        public float PitchRad { get; private set; }
        public float SteerRad { get; private set; }
        public float CrankRad { get; private set; }

        public static StubBike Build(BikeSpec spec, Transform parent = null)
        {
            var go = new GameObject("Stub_" + spec.Id);
            if (parent != null) go.transform.SetParent(parent, false);
            var bike = go.AddComponent<StubBike>();
            bike.Spec = spec;
            bike.Make();
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = OpenCity.Tiers.PhysicsLayers.Vehicle;
            bike.SetPose(Vector3.zero, 0f, 0f, 0f, 0f, 0f);
            return bike;
        }

        /// <summary>Places and poses the bike: ground point and heading, then lean, pitch, steer and crank (radians).</summary>
        public void SetPose(Vector3 ground, float yawDeg, float leanRad, float pitchRad, float steerRad, float crankRad)
        {
            GroundPosition = ground; YawDeg = yawDeg; LeanRad = leanRad; PitchRad = pitchRad; SteerRad = steerRad; CrankRad = crankRad;
            var body = Quaternion.Euler(0f, yawDeg, 0f);
            var roll = Quaternion.AngleAxis(leanRad * Mathf.Rad2Deg, Vector3.forward);
            var lift = Quaternion.AngleAxis(-pitchRad * Mathf.Rad2Deg, Vector3.right);
            var pivot = new Vector3(0f, 0f, pitchRad > 0f ? Spec.RearAxle.z : Spec.FrontAxle.z);
            transform.SetPositionAndRotation(ground + body * (pivot - lift * pivot), body * lift * roll);
            if (SteerF != null) SteerF.localRotation = steerRest * Quaternion.AngleAxis(-steerRad * Mathf.Rad2Deg, Vector3.up);
            if (Crank != null)
            {
                float deg = Mathf.Repeat(crankRad * Mathf.Rad2Deg, 360f);
                Crank.localRotation = crankRest * Quaternion.AngleAxis(deg, Vector3.right);
                PedalL.localRotation = Quaternion.AngleAxis(-deg, Vector3.right) * pedalLRest;
                PedalR.localRotation = Quaternion.AngleAxis(-deg, Vector3.right) * pedalRRest;
            }
        }

        /// <summary>Turns the wheels by a distance rolled (for the look of motion in the sequences).</summary>
        public void Roll(float metres)
        {
            spinF += metres / Spec.WheelRadiusF * Mathf.Rad2Deg;
            spinR += metres / Spec.WheelRadiusR * Mathf.Rad2Deg;
            if (WheelF != null) WheelF.localRotation = wheelFRest * Quaternion.AngleAxis(spinF, Vector3.right);
            if (WheelR != null) WheelR.localRotation = wheelRRest * Quaternion.AngleAxis(spinR, Vector3.right);
        }

        Transform Node(string name, Transform parent, Vector3 modelPos, Quaternion? modelRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(transform.TransformPoint(modelPos), transform.rotation * (modelRot ?? Quaternion.identity));
            return go.transform;
        }

        void Make()
        {
            var s = Spec;
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var paint = Mat("Paint", s.Paint, 0.55f);
            var accent = Mat("Accent", s.Accent, 0.4f);
            var rubber = Mat("Rubber", new Color(0.06f, 0.06f, 0.065f), 0.25f);
            var metal = Mat("Metal", new Color(0.62f, 0.63f, 0.65f), 0.75f);
            var dark = Mat("Dark", new Color(0.16f, 0.16f, 0.17f), 0.35f);
            var saddle = Mat("Saddle", new Color(0.33f, 0.21f, 0.13f), 0.3f);

            var bodyT = Node("Body", transform, Vector3.zero);

            // Steering: Steer_F on the steering axis (local +Y along it), the bars and grips under it.
            Vector3 axis = s.SteeringAxisDir.normalized;
            var steerRot = Quaternion.FromToRotation(Vector3.up, axis);
            SteerF = Node("Steer_F", transform, s.HeadTubeBottom, steerRot);
            steerRest = SteerF.localRotation;
            var forkLower = Node("Fork_Lower", SteerF, s.HeadTubeBottom, steerRot);
            WheelF = Node("Wheel_F", forkLower, s.FrontAxle);
            wheelFRest = WheelF.localRotation;
            Wheel(WheelF, s.FrontAxle, "Tire_F", s.WheelRadiusF, Mathf.Max(0.035f, s.TyreWidthF), rubber, metal, accent);
            Handlebar = Node("Handlebar", SteerF, s.StemTop);
            Node("HP_Grip_L", Handlebar, s.GripL);
            Node("HP_Grip_R", Handlebar, s.GripR);
            Tube(SteerF, s.HeadTubeBottom, s.HeadTubeTop, s.IsBicycle ? 0.022f : 0.035f, paint);
            Tube(SteerF, s.HeadTubeTop, s.StemTop, s.IsBicycle ? 0.014f : 0.03f, metal);
            Vector3 barMid = new Vector3(0f, (s.GripL.y + s.StemTop.y) * 0.5f, (s.GripL.z + s.StemTop.z) * 0.5f);
            Tube(Handlebar, s.StemTop, barMid, 0.012f, metal);
            Tube(Handlebar, barMid, s.GripL, 0.011f, metal);
            Tube(Handlebar, barMid, s.GripR, 0.011f, metal);
            Tube(Handlebar, s.GripL + Vector3.left * 0.06f, s.GripL + Vector3.right * 0.06f, 0.017f, dark);
            Tube(Handlebar, s.GripR + Vector3.left * 0.06f, s.GripR + Vector3.right * 0.06f, 0.017f, dark);
            foreach (float side in new[] { -1f, 1f })
                Tube(forkLower, s.HeadTubeBottom + Vector3.right * side * 0.055f, s.FrontAxle + Vector3.right * side * 0.055f, s.IsBicycle ? 0.012f : 0.03f, s.IsBicycle ? paint : metal);

            // Rear: the swingarm (motorcycle) or the frame carries Steer_R and the rear wheel.
            Transform rearParent = transform;
            if (!s.IsBicycle)
            {
                Swingarm = Node("Swingarm", transform, s.SwingarmPivot);
                rearParent = Swingarm;
                foreach (float side in new[] { -1f, 1f })
                    Tube(Swingarm, s.SwingarmPivot + Vector3.right * side * 0.09f, s.RearAxle + Vector3.right * side * 0.1f, 0.025f, dark);
            }
            var steerR = Node("Steer_R", rearParent, s.RearAxle);
            WheelR = Node("Wheel_R", steerR, s.RearAxle);
            wheelRRest = WheelR.localRotation;
            Wheel(WheelR, s.RearAxle, "Tire_R", s.WheelRadiusR, Mathf.Max(0.035f, s.TyreWidthR), rubber, metal, accent);

            if (s.IsBicycle) Bicycle(bodyT, paint, accent, metal, dark, saddle);
            else Motorcycle(bodyT, paint, accent, metal, dark, saddle);

            // Hard points on the body.
            Node("HP_Seat", bodyT, s.Seat);
            Node("HP_FootDown_L", bodyT, s.FootDownL);
            foreach (var kv in s.Points)
            {
                string n = kv.Key switch
                {
                    "lampHead" => "HP_LampHead",
                    "lampTail" => "HP_LampTail",
                    "indicatorFL" => "HP_Indicator_FL",
                    "indicatorFR" => "HP_Indicator_FR",
                    "indicatorRL" => "HP_Indicator_RL",
                    "indicatorRR" => "HP_Indicator_RR",
                    _ => null,
                };
                if (n != null) Node(n, bodyT, kv.Value);
            }
            Node("HP_FrontAxle", forkLower, s.FrontAxle);
            Node("HP_RearAxle", steerR, s.RearAxle);
            if (s.Points.TryGetValue("lampHead", out var lamp)) Box(Handlebar, lamp, new Vector3(0.09f, 0.07f, 0.06f), Quaternion.identity, accent);
            var stand = Node("Kickstand", bodyT, s.Points.TryGetValue("kickstandPivot", out var kp) ? kp : new Vector3(-0.08f, 0.28f, -0.18f));
            Tube(stand, stand.localPosition, stand.localPosition + new Vector3(0f, -0.04f, -0.24f), 0.008f, metal);
        }

        void Bicycle(Transform body, Material paint, Material accent, Material metal, Material dark, Material saddleMat)
        {
            var s = Spec;
            Vector3 bb = s.BottomBracket;
            Vector3 seatTubeTop = Vector3.Lerp(bb, s.SaddleTop, 0.72f);
            Tube(body, s.HeadTubeBottom, bb, 0.019f, paint);                      // down tube
            Tube(body, bb, seatTubeTop, 0.017f, paint);                             // seat tube
            Tube(body, Vector3.Lerp(s.HeadTubeBottom, s.HeadTubeTop, 0.55f), Vector3.Lerp(bb, seatTubeTop, 0.55f), 0.016f, paint); // low step-through tube
            Tube(body, seatTubeTop, s.SaddleTop - new Vector3(0f, 0.04f, 0f), 0.0135f, metal); // seat post
            foreach (float side in new[] { -1f, 1f })
            {
                Tube(body, bb + Vector3.right * side * 0.03f, s.RearAxle + Vector3.right * side * 0.06f, 0.009f, paint); // chain stays
                Tube(body, seatTubeTop + Vector3.right * side * 0.015f, s.RearAxle + Vector3.right * side * 0.06f, 0.008f, paint); // seat stays
            }
            Box(body, s.SaddleTop - new Vector3(0f, 0.025f, 0f) + Vector3.back * 0.01f, new Vector3(0.17f, 0.055f, 0.27f), Quaternion.identity, saddleMat);
            // Rear rack over the wheel and its struts.
            float rackY = s.RearAxle.y + s.WheelRadiusR + 0.06f;
            Box(body, new Vector3(0f, rackY, s.RearAxle.z + 0.04f), new Vector3(0.13f, 0.015f, 0.36f), Quaternion.identity, dark);
            foreach (float side in new[] { -1f, 1f })
                Tube(body, new Vector3(side * 0.06f, rackY, s.RearAxle.z - 0.1f), s.RearAxle + Vector3.right * side * 0.065f, 0.006f, dark);
            // Mudguards as thin arcs would be nice; a flat strip reads well enough from the side.
            Box(body, new Vector3(0f, s.FrontAxle.y + s.WheelRadiusF + 0.03f, s.FrontAxle.z), new Vector3(0.05f, 0.01f, 0.36f), Quaternion.identity, accent);

            // Crank (rotates about local X at the bottom bracket): the right arm up at rest, the left down, pedals at the ends.
            Crank = Node("Crank", body, bb);
            crankRest = Crank.localRotation;
            Cylinder(Crank, bb + Vector3.right * 0.06f, Vector3.right, 0.1f, 0.006f, dark);
            PedalR = Node("Pedal_R", Crank, bb + new Vector3(s.PedalSpindleX, s.CrankLength, 0f));
            PedalL = Node("Pedal_L", Crank, bb + new Vector3(-s.PedalSpindleX, -s.CrankLength, 0f));
            pedalLRest = PedalL.localRotation;
            pedalRRest = PedalR.localRotation;
            Box(Crank, bb + new Vector3(0.085f, s.CrankLength * 0.5f, 0f), new Vector3(0.012f, s.CrankLength + 0.03f, 0.025f), Quaternion.identity, metal);
            Box(Crank, bb + new Vector3(-0.085f, -s.CrankLength * 0.5f, 0f), new Vector3(0.012f, s.CrankLength + 0.03f, 0.025f), Quaternion.identity, metal);
            Box(PedalR, bb + new Vector3(s.PedalSpindleX, s.CrankLength, 0f), new Vector3(0.1f, 0.022f, 0.075f), Quaternion.identity, dark);
            Box(PedalL, bb + new Vector3(-s.PedalSpindleX, -s.CrankLength, 0f), new Vector3(0.1f, 0.022f, 0.075f), Quaternion.identity, dark);
            Node("HP_Foot_R", PedalR, bb + new Vector3(s.PedalSpindleX, s.CrankLength, 0f));
            Node("HP_Foot_L", PedalL, bb + new Vector3(-s.PedalSpindleX, -s.CrankLength, 0f));
        }

        void Motorcycle(Transform body, Material paint, Material accent, Material metal, Material dark, Material seatMat)
        {
            var s = Spec;
            Vector3 seat = s.SaddleTop;
            Box(body, new Vector3(0f, s.HeadTubeTop.y - 0.04f, (s.HeadTubeTop.z + seat.z) * 0.5f + 0.06f), new Vector3(0.3f, 0.22f, 0.5f), Quaternion.Euler(-8f, 0f, 0f), paint); // tank
            Box(body, new Vector3(0f, seat.y - 0.045f, seat.z - 0.2f), new Vector3(0.28f, 0.09f, 0.62f), Quaternion.identity, seatMat);        // seat
            Box(body, new Vector3(0f, seat.y - 0.06f, seat.z - 0.62f), new Vector3(0.2f, 0.1f, 0.32f), Quaternion.Euler(-10f, 0f, 0f), paint); // tail
            Box(body, new Vector3(0f, 0.44f, 0.16f), new Vector3(0.34f, 0.34f, 0.44f), Quaternion.identity, dark);                      // engine
            Box(body, new Vector3(0f, 0.62f, -0.12f), new Vector3(0.22f, 0.22f, 0.26f), Quaternion.identity, dark);                     // airbox
            Tube(body, s.HeadTubeTop, s.SwingarmPivot + Vector3.up * 0.18f, 0.03f, dark);                                               // spine
            Tube(body, s.HeadTubeBottom, new Vector3(0f, 0.25f, 0.3f), 0.025f, dark);                                                    // down tube
            Tube(body, new Vector3(0.12f, 0.32f, 0.2f), new Vector3(0.16f, 0.38f, -0.75f), 0.045f, metal);                              // exhaust (right)
            foreach (var (name, p) in new[] { ("HP_Foot_L", s.FootL ?? new Vector3(-0.19f, 0.32f, -0.14f)), ("HP_Foot_R", s.FootR ?? new Vector3(0.19f, 0.32f, -0.14f)) })
            {
                Node(name, body, p);
                Cylinder(body, p, Vector3.right, 0.11f, 0.014f, metal);
                Tube(body, new Vector3(Mathf.Sign(p.x) * 0.12f, p.y + 0.02f, p.z + 0.02f), p, 0.012f, dark);
            }
        }

        void Wheel(Transform wheel, Vector3 at, string tyreName, float radius, float width, Material rubber, Material rim, Material accent)
        {
            var tyre = Cylinder(wheel, at, Vector3.right, width, radius, rubber);
            tyre.name = tyreName;
            Cylinder(wheel, at, Vector3.right, width + 0.004f, radius * 0.86f, rim).name = "Rim";
            Cylinder(wheel, at, Vector3.right, width + 0.012f, radius * 0.12f, rubber).name = "Hub";
            // Two spokes so the spin shows.
            Box(wheel, at, new Vector3(width + 0.01f, radius * 1.7f, 0.025f), Quaternion.identity, accent);
            Box(wheel, at, new Vector3(width + 0.01f, 0.025f, radius * 1.7f), Quaternion.identity, accent);
        }

        // Proxy primitives in the model frame (the bike is at the origin while it is built), parented to keep the hierarchy.
        GameObject Tube(Transform parent, Vector3 a, Vector3 b, float radius, Material m)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(transform.TransformPoint((a + b) * 0.5f), transform.rotation * Quaternion.FromToRotation(Vector3.up, len > 1e-5f ? d / len : Vector3.up));
            SetWorldScale(go.transform, new Vector3(radius * 2f, len * 0.5f, radius * 2f));
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        GameObject Cylinder(Transform parent, Vector3 centre, Vector3 axis, float length, float radius, Material m)
        {
            var go = Tube(parent, centre - axis.normalized * length * 0.5f, centre + axis.normalized * length * 0.5f, radius, m);
            return go;
        }

        GameObject Box(Transform parent, Vector3 centre, Vector3 size, Quaternion rot, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(transform.TransformPoint(centre), transform.rotation * rot);
            SetWorldScale(go.transform, size);
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        static void SetWorldScale(Transform t, Vector3 world)
        {
            // Parents are unscaled (all nodes are empties at unit scale), so the local scale is the world scale.
            t.localScale = world;
        }

        Material Mat(string name, Color c, float smoothness)
        {
            if (mats.TryGetValue(name, out var m)) return m;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            m = new Material(shader) { name = "Stub" + name };
            m.SetColor("_BaseColor", c);
            m.color = c;
            m.SetFloat("_Smoothness", smoothness);
            if (name == "Metal") m.SetFloat("_Metallic", 0.8f);
            mats[name] = m;
            return m;
        }

        void OnDestroy()
        {
            foreach (var m in mats.Values) if (m != null) Destroy(m);
        }
    }
}
