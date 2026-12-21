using GameSystems.Weapons;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane phone (BACKLOG 71): the player's phone in the left hand while it is up, on foot with no gun out. The hand is placed as a
    /// support hand is (the hand frame on a socket, LimbIK, finger curls), the phone then follows the hand that actually got there:
    /// before the chest, its screen to the eyes, the head a little down to it. The arm eases in and out over whatever the legs do.
    /// The phone has no collider: it is held 30 cm before the chest for as long as a page is read, inside the player's own capsule's
    /// reach, and must neither push the player nor stop a bullet or the camera.
    /// </summary>
    public sealed partial class PlayerWeapons
    {
        /// <summary>The phone is up (the session sets it each frame).</summary>
        public bool PhoneOut { get; set; }
        /// <summary>How far the hand is up with it (0 away, 1 up), and the prop while it shows.</summary>
        public float PhoneWeight { get; private set; }
        public GameObject PhoneModel => phone != null && phone.activeSelf ? phone : null;

        const float PhoneRaise = 0.28f, PhoneTilt = 22f;
        static readonly Vector3 PhoneBox = new Vector3(0.074f, 0.152f, 0.010f);
        // the palm behind the phone: across its lower half, the fingers up round the far edge
        static readonly HandFrame PhoneHold = new HandFrame(new WeaponPoint(0, 1, 0), new WeaponPoint(0, 0, -1), 0.9, 0.022);
        static readonly double[] PhoneCurl = { 0.3, 0.42, 0.36, 0.36, 0.42 };

        GameObject phone;
        Material phoneBody, phoneScreen;
        Texture2D phonePicture;
        float phoneUp;

        void PosePhone(bool can, float dt)
        {
            can &= leftRig != null && leftArm != null && head != null;
            // a gun drawn or a car door reached for takes the arm at once
            phoneUp = can ? Mathf.MoveTowards(phoneUp, PhoneOut ? 1f : 0f, dt / PhoneRaise) : 0f;
            float w = PhoneWeight = phoneUp * phoneUp * (3f - 2f * phoneUp);
            if (w <= 0f)
            {
                if (phone != null && phone.activeSelf) phone.SetActive(false);
                return;
            }
            UpdateTier();
            if (phone == null) phone = MakePhone();
            if (!phone.activeSelf) { phone.SetActive(true); leftArm.Reset(); }

            float k = bodyScale;
            Transform root = motor.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, fwd);
            Vector3 eyes = head.position + (Vector3.up * 0.07f + fwd * 0.08f) * k;
            Vector3 at = head.position + (fwd * 0.33f - Vector3.up * 0.2f - right * 0.05f) * k;
            Vector3 face = (eyes - at).normalized; // the way the screen looks
            Vector3 top = Vector3.ProjectOnPlane(Vector3.up, face).normalized;
            Vector3 knuckles = Quaternion.AngleAxis(-PhoneTilt, face) * top; // toward the body's middle from the left
            if (Vector3.Dot(knuckles, right) < 0f) knuckles = Quaternion.AngleAxis(PhoneTilt, face) * top;
            leftRig.Target(at - top * (0.02f * k), knuckles, -face, PhoneHold, k, out var wrist, out var handRot);
            Vector3 pole = (leftUpper != null ? leftUpper.position : wrist) - Vector3.up * 0.5f - right * 0.12f + fwd * 0.05f;
            leftArm.Solve(wrist, w, pole, handRot);
            if (Tier.Fingers) Curl(leftRig, PhoneCurl, w);
            if (Tier.Look)
            {
                Vector3 now = head.rotation * headForwardLocal;
                head.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(now, (at - eyes).normalized), 0.45f * w) * head.rotation;
            }

            // where the hand is: the back of the hand away from the screen, the phone's long side turned back out of the hand's tilt
            Vector3 palm = -(leftRig.Hand.rotation * leftRig.D), f = leftRig.Hand.rotation * leftRig.F;
            Vector3 up = Quaternion.AngleAxis(Vector3.SignedAngle(knuckles, top, face), palm) * f;
            phone.transform.SetPositionAndRotation(leftRig.Socket(PhoneHold, k) + up * (0.02f * k), Quaternion.LookRotation(-palm, up));
            // out of a pocket: it grows out of nothing in no more than the first moment of the raise
            phone.transform.localScale = Vector3.one * (k * Mathf.Clamp01(w * 4f));
        }

        /// <summary>A dark slab with a lit screen: the clock's block, the amber line and the rows of the phone's own page.</summary>
        GameObject MakePhone()
        {
            // unlit, from the mission marker's material, so its shader variant is surely in the build
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            Material Plain(string name, Color color, Texture2D picture)
            {
                var m = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                m.name = name;
                m.SetTexture("_BaseMap", picture);
                m.mainTexture = picture;
                m.SetColor("_BaseColor", color);
                m.SetFloat("_ZWrite", 1f);
                m.SetFloat("_Cull", 2f);
                return m;
            }
            phonePicture = new Texture2D(32, 64, TextureFormat.RGBA32, false) { name = "Player phone screen", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[32 * 64];
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 32; x++)
                {
                    int down = 63 - y;
                    Color32 c = new Color32(38, 58, 64, 255);
                    if (x < 2) c = new Color32(240, 199, 126, 255);
                    else if (down >= 5 && down < 12 && x >= 5 && x < 18) c = new Color32(235, 233, 226, 255);
                    else if (down >= 18 && down < 58 && (down - 18) % 8 < 6 && x >= 5 && x < 28) c = (down - 18) / 8 == 1 ? new Color32(214, 180, 118, 255) : new Color32(86, 116, 122, 255);
                    pixels[y * 32 + x] = c;
                }
            phonePicture.SetPixels32(pixels);
            phonePicture.Apply(false, true);
            phoneBody = Plain("Player phone", new Color(0.035f, 0.045f, 0.055f, 1f), Texture2D.whiteTexture);
            phoneScreen = Plain("Player phone screen", new Color(0.8f, 0.8f, 0.8f, 1f), phonePicture);
            var go = new GameObject("Player phone") { layer = 2 };
            go.transform.SetParent(transform, false);
            void Part(PrimitiveType type, string name, Vector3 at, Vector3 size, Material material)
            {
                var part = GameObject.CreatePrimitive(type);
                part.name = name;
                part.layer = 2;
                DestroyImmediate(part.GetComponent<Collider>()); // held: see above
                part.transform.SetParent(go.transform, false);
                part.transform.localPosition = at;
                part.transform.localScale = size;
                var r = part.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = material;
            }
            Part(PrimitiveType.Cube, "Body", Vector3.zero, PhoneBox, phoneBody);
            // a quad is seen from its -Z: the phone's -Z is its screen side
            Part(PrimitiveType.Quad, "Screen", new Vector3(0, 0, -PhoneBox.z * 0.5f - 0.0006f), new Vector3(PhoneBox.x * 0.9f, PhoneBox.y * 0.93f, 1f), phoneScreen);
            go.SetActive(false);
            return go;
        }

        void ForgetPhone()
        {
            if (phone != null) Destroy(phone);
            if (phoneBody != null) Destroy(phoneBody);
            if (phoneScreen != null) Destroy(phoneScreen);
            if (phonePicture != null) Destroy(phonePicture);
        }
    }
}
