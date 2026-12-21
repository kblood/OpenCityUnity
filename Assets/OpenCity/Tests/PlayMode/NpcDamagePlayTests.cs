using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.HitReact;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane npc-damage (BACKLOG 8, 9, 13): the real player and the real crowd (the export's walkers round the plaza spawn) on a flat
    /// floor, game time at 60 frames a second. A rifle kills a held walker in three chest hits; a person between the gun and the mark
    /// takes the round (and one between the camera and the player does not); a car at 50 km/h knocks a walker down, who gets up
    /// again; a cowering walker crouches and stands again once it is calm.
    /// </summary>
    [PrebuildSetup(typeof(CrowdMeshesReady))]
    public class NpcDamagePlayTests
    {
        GameObject ground, cameraObject, player, crowdObject, wall;
        PlayerMotor motor;
        PlayerCamera follow;
        PlayerWeapons weapons;
        Keyboard keyboard;
        Mouse mouse;
        StandIns standIns;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(-300f, -1f, 280f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            // the session's spawn on the plaza (browser 295.6, 277.7; the engine's x mirrored)
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(-295.6f, 0.02f, 277.7f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            weapons = PlayerWeapons.Install(motor, follow);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(mouse);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            if (standIns != null) PeopleHits.Unregister(standIns);
            standIns = null;
            foreach (var o in new[] { crowdObject, player, cameraObject, ground, wall }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        // ---- helpers -------------------------------------------------------------------------------------------------------------

        CrowdDirector crowd;
        CrowdDamage harm;

        /// <summary>The crowd at the spawn with its damage; near rigs pose without a camera drawing them (-nographics).</summary>
        IEnumerator StartCrowd()
        {
            crowdObject = new GameObject("Crowd");
            crowd = crowdObject.AddComponent<CrowdDirector>();
            crowd.focus = player.transform;
            harm = crowdObject.AddComponent<CrowdDamage>();
            weapons.Fired += shot => crowd.Alarm(shot.Origin, shot.Loudness);
            for (int i = 0; i < 60 * 60 && !(crowd.Running && crowd.Rigs != null && crowd.Rigs.Ready && crowd.NearShown >= 3); i++)
            {
                yield return null;
                if (crowd.Rigs != null && crowd.Rigs.NearCull)
                {
                    crowd.Rigs.NearCull = false;
                    foreach (var r in crowd.Rigs.All) r.NearCull = false;
                }
            }
            Assert.IsNull(crowd.Problem, crowd.Problem);
            Assert.IsTrue(crowd.Running, "the crowd runs");
            Assert.GreaterOrEqual(crowd.NearShown, 3, "near walkers drawn as rigs");
        }

        /// <summary>A walker drawn as a near rig <paramref name="min"/>-<paramref name="max"/> m from the player, held there facing him.</summary>
        IEnumerator HoldWalker(float min, float max, Action<CrowdBody> found)
        {
            CrowdBody pick = null;
            for (int i = 0; i < 60 * 20 && pick == null; i++)
            {
                Vector3 me = player.transform.position;
                float best = float.PositiveInfinity;
                foreach (var r in crowd.NearRigs())
                {
                    float d = Vector3.Distance(r.transform.position, me);
                    int at = crowd.Present(r.Slot, r.Generation);
                    if (d < min || d > max || d >= best || at < 0 || crowd.DrawnAt(at).Mode == "flee") continue;
                    best = d;
                    pick = r;
                }
                if (pick == null) yield return null;
            }
            Assert.IsNotNull(pick, $"a walker drawn {min}-{max} m from the plaza spawn");
            crowd.Witness(pick.Slot, pick.Generation, 60, player.transform.position);
            for (int i = 0; i < 30; i++) yield return null;
            found(pick);
        }

        void Press(Key key) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        void Release() => InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        void Buttons(bool right, bool left = false)
        {
            var state = new MouseState();
            if (right) state = state.WithButton(MouseButton.Right);
            if (left) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, state);
        }

        IEnumerator Draw(Key key)
        {
            Press(key);
            yield return null;
            yield return null;
            Release();
            Buttons(right: true);
            for (int i = 0; i < 45; i++) yield return null;
        }

        /// <summary>Turns the camera over a few frames so that the crosshair covers <paramref name="at"/>, the aim held.</summary>
        IEnumerator AimAt(Func<Vector3> at, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                Vector3 d = at() - cameraObject.transform.position;
                if (d.sqrMagnitude > 1e-4f)
                {
                    d.Normalize();
                    motor.cameraYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    motor.cameraPitch = Mathf.Clamp(-Mathf.Asin(d.y), motor.pitchMin, PlayerMotor.PitchMax);
                }
                Buttons(right: true);
                yield return null;
            }
        }

        IEnumerator Fire()
        {
            Buttons(right: true, left: true);
            yield return null;
            Buttons(right: true);
            yield return null;
        }

        static Vector3 Chest(CrowdBody rig)
        {
            var anim = rig.Animator;
            var chest = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
            return chest != null ? chest.position : rig.transform.position + Vector3.up * 1.2f;
        }

        // ---- BACKLOG 8 -----------------------------------------------------------------------------------------------------------

        [UnityTest, Timeout(400000)]
        public IEnumerator ARifleKillsAHeldWalkerInThreeChestHits()
        {
            yield return StartCrowd();
            CrowdBody target = null;
            yield return HoldWalker(5f, 14f, r => target = r);
            int slot = target.Slot, generation = target.Generation;
            yield return Draw(Key.Digit3);
            Assert.AreEqual("corvid", weapons.Current?.Id, "3 draws the rifle");
            Assert.AreEqual(3, PersonHealth.HitsToKill(weapons.CurrentAmmo.Stats.Damage, Region.Chest), "the rifle's 47 kills in three chest hits");
            int hitsOnHim = 0, shots = 0;
            var regions = new List<Region>();
            harm.Harmed += r => { if (r.Victim == $"walker:{slot}#{generation}") { hitsOnHim++; regions.Add(r.Region); } };
            for (; shots < 8 && harm.StateOf(slot, generation) != BodyState.Dead; shots++)
            // a walker the second round knocks down is still hit where he lies
            {
                yield return AimAt(() => Chest(target), 10);
                yield return Fire();
                for (int i = 0; i < 12; i++) { Buttons(right: true); yield return null; }
            }
            string seen = $"{shots} shots, {hitsOnHim} hits on him ({string.Join(", ", regions)}), state {harm.StateOf(slot, generation)}, health {harm.HealthOf(slot, generation)}";
            Assert.IsFalse(harm.Walking(slot, generation), "the walker went down: " + seen);
            Assert.AreEqual(BodyState.Dead, harm.StateOf(slot, generation), seen);
            // three hits anywhere but the head (47 each), two with a head hit among them (x1.6)
            if (regions.Contains(Region.Head)) Assert.That(hitsOnHim, Is.InRange(2, 3), seen);
            else Assert.AreEqual(3, hitsOnHim, seen);
            Assert.AreEqual(1, harm.Kills, seen);
            Assert.GreaterOrEqual(harm.Bodies, 1, "a body lies there");
            // the crowd no longer draws him; the slot goes to someone else
            for (int i = 0; i < 10; i++) yield return null;
            Assert.IsFalse(crowd.Rigs.TryBound(slot, out var rig) && rig.Generation == generation, "the crowd does not draw the dead walker");
            Buttons(right: false);
        }

        /// <summary>Test people: standing capsules at given feet, counting their hits.</summary>
        sealed class StandIns : IPeople
        {
            public readonly List<Vector3> Feet = new List<Vector3>();
            public readonly int[] Hits = new int[8];

            public bool Raycast(Ray ray, float max, out PersonHit hit)
            {
                hit = default;
                bool any = false;
                for (int i = 0; i < Feet.Count; i++)
                {
                    if (!PeopleHits.Standing(ray, max, Feet[i], 1f, out float d, out Vector3 n, out Region region) || d > max) continue;
                    max = d;
                    any = true;
                    hit = new PersonHit { Distance = d, Point = ray.origin + ray.direction * d, Normal = n, Region = region, Owner = this, Id = i, Feet = Feet[i] };
                }
                return any;
            }

            public void Hurt(in PersonHit hit, double damage, Vector3 dir, float impulse, HitCause cause, bool byPlayer) => Hits[hit.Id]++;
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator APersonBetweenTheGunAndTheMarkTakesTheRound()
        {
            // a wall 14 m ahead to aim at
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Vector3 me = player.transform.position;
            wall.transform.position = me + new Vector3(0f, 1.5f, 14f);
            wall.transform.localScale = new Vector3(8f, 3f, 0.5f);
            motor.cameraYaw = 0f;
            yield return Draw(Key.Digit1);
            Vector3 mark = me + new Vector3(0f, 1.3f, 13.75f);
            yield return AimAt(() => mark, 20);
            yield return Fire();
            Assert.AreEqual(1, weapons.Shots, "the pistol fired");
            var first = weapons.LastShot;
            Assert.IsTrue(first.FirstHit, "the round hit the wall");
            Assert.AreEqual(0, first.PeopleHits);
            // a person on the line from the muzzle to the mark, halfway; one at the mark; one between the camera and the player
            Vector3 half = Vector3.Lerp(first.Muzzle, first.FirstEnd, 0.5f);
            Vector3 cam = cameraObject.transform.position;
            Vector3 behind = Vector3.Lerp(cam, me + Vector3.up * 1.4f, 0.45f);
            standIns = new StandIns();
            standIns.Feet.Add(new Vector3(half.x, me.y, half.z));
            standIns.Feet.Add(new Vector3(first.FirstEnd.x, me.y, first.FirstEnd.z) - Vector3.forward * 0.4f);
            standIns.Feet.Add(new Vector3(behind.x, me.y, behind.z));
            PeopleHits.Register(standIns);
            for (int i = 0; i < 40; i++) { Buttons(right: true); yield return null; } // the pistol's interval and recoil settle
            yield return AimAt(() => mark, 20);
            yield return Fire();
            var shot = weapons.LastShot;
            Assert.AreEqual(2, weapons.Shots, "the second round fired");
            Assert.AreEqual(1, standIns.Hits[0], "the person between the gun and the mark took the round");
            Assert.AreEqual(0, standIns.Hits[1], "the person at the mark was covered");
            Assert.AreEqual(0, standIns.Hits[2], "the person between the camera and the player was not shot");
            Assert.AreEqual(1, shot.PeopleHits);
            Assert.Less(Vector2.Distance(new Vector2(shot.FirstEnd.x, shot.FirstEnd.z), new Vector2(half.x, half.z)), PeopleHits.BodyRadius + 0.15f,
                $"the tracer ends at the person ({shot.FirstEnd} vs {half})");
            Buttons(right: false);
        }

        // ---- BACKLOG 13 ----------------------------------------------------------------------------------------------------------

        [UnityTest, Timeout(400000)]
        public IEnumerator ACarAt50KmhKnocksAWalkerDownWhoGetsUpAgain()
        {
            yield return StartCrowd();
            CrowdBody target = null;
            yield return HoldWalker(4f, 14f, r => target = r);
            int slot = target.Slot, generation = target.Generation;
            crowd.ToBrowser(target.transform.position, out double wx, out double wz);
            // a car along the browser's +z at 13.9 m/s (50 km/h), its nose 2 m short of the walker: too late to step aside
            const double speed = 50 / 3.6, halfLength = 2.25, halfWidth = 0.95;
            double cz = wz - halfLength - 2.0, yaw = 0;
            var halts = new List<string>();
            bool driving = true;
            harm.CollectCars = into =>
            {
                if (!driving) return;
                cz += speed * Time.deltaTime;
                into.Add(new CrowdDamage.Car { Id = "test-car", X = wx, Z = cz, Yaw = yaw, Speed = speed, HalfLength = halfLength, HalfWidth = halfWidth });
            };
            harm.Halt = (id, s) => halts.Add(id);
            for (int i = 0; i < 60 && harm.Walking(slot, generation); i++) yield return null;
            driving = false;
            Assert.IsFalse(harm.Walking(slot, generation), "the car knocked the walker down");
            Assert.AreEqual(BodyState.Down, harm.StateOf(slot, generation));
            Assert.AreEqual(PersonHealth.Max - CarImpact.Damage(speed), harm.HealthOf(slot, generation), 1e-6, "hurt by the impact speed (68), alive");
            Assert.GreaterOrEqual(harm.CarHits, 1, "a walker beside him may be hit too");
            CollectionAssert.Contains(halts, "test-car", "the driver stops");
            for (int i = 0; i < 50; i++) yield return null;
            float tilt = Vector3.Angle(target.transform.up, Vector3.up);
            Assert.Greater(tilt, 45f, "the walker lies on the ground");
            // down for 0.7 + 4 s, then 0.9 s getting up: back in the crowd, standing
            for (int i = 0; i < 60 * 9 && !harm.Walking(slot, generation); i++) yield return null;
            Assert.IsTrue(harm.Walking(slot, generation), "the walker got up again");
            Assert.GreaterOrEqual(harm.GotUp, 1);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.IsTrue(crowd.Present(slot, generation) >= 0, "the crowd has them again");
            Assert.IsTrue(crowd.Rigs.TryBound(slot, out var rig) && rig.Generation == generation, "drawn by a rig again");
            Assert.Less(Vector3.Angle(rig.transform.up, Vector3.up), 5f, "standing");
        }

        // ---- BACKLOG 9 -----------------------------------------------------------------------------------------------------------

        [UnityTest, Timeout(400000)]
        public IEnumerator ACoweringWalkerCrouchesAndGetsUpAfterTheCalm()
        {
            yield return StartCrowd();
            crowd.Alarm(player.transform.position, 35f);
            int slot = -1, generation = -1;
            for (int i = 0; i < 60 * 3 && slot < 0; i++)
            {
                yield return null;
                for (int k = 0; k < crowd.DrawnCount; k++)
                {
                    var w = crowd.DrawnAt(k);
                    if (w.Mode != "cower" || !crowd.Rigs.TryBound(w.Slot, out var r) || r.Generation != w.Generation || r.Band != CrowdBody.NearBand) continue;
                    slot = w.Slot;
                    generation = w.Generation;
                    break;
                }
            }
            Assert.GreaterOrEqual(slot, 0, "a walker drawn near cowers at the alarm");
            float most = 0f;
            for (int i = 0; i < 60; i++)
            {
                yield return null;
                most = Mathf.Max(most, harm.CowerWeight(slot, generation));
            }
            Assert.Greater(most, 0.9f, "crouched");
            Assert.Greater(harm.CowerPosedTotal, 0, "the crouch was posed on a rig");
            // calm: the cower ends 4.5 s after the alarm, the crouch eases out
            bool up = false;
            for (int i = 0; i < 60 * 10 && !up; i++)
            {
                yield return null;
                up = crowd.WalkerOf(slot, out _, out _, out string mode) && mode != "cower" && harm.CowerWeight(slot, generation) == 0f;
            }
            Assert.IsTrue(up, "the walker stood up again once it was calm");
        }
    }
}
