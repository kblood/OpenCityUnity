using System;
using GameSystems.Missions;
using GameSystems.Wanted;
using OpenCity.Crowd;
using OpenCity.MissionCars;
using OpenCity.Missions;
using OpenCity.Traffic;
using OpenCity.Wanted;
using OpenCity.Weapons;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The missions' people and police in a play session (lane mission-objectives, BACKLOG 23), the <see cref="IMissionCast"/> of
    /// the <see cref="MissionDirector"/>: an eliminate objective's guard and a follow objective's contact are crowd walkers pinned to
    /// the mission (<see cref="MissionWalkers"/>), an escape objective's rival is a traffic car that hunts the player
    /// (<see cref="MissionRival"/>), a heat objective's alarm is a store robbery reported at the player (2 stars, the browser's
    /// <c>crime('storeRobbery')</c>), and the facts are the session's own: the stars, down (<see cref="DownedPlayer"/>) and busted
    /// (<see cref="PoliceHost.Busting"/>). A guard shot near or aimed at runs from the player (and an eliminate objective fails once
    /// he is far enough away: <see cref="ObjectiveWatch"/>). A retry clears the wanted level first (the browser's restore), then the
    /// objective's alarm sounds again if it has heat on retry. Main thread, ticked every frame.
    /// </summary>
    public sealed class SessionCast : MonoBehaviour, IMissionCast, IMissionCheckpoint
    {
        /// <summary>A guard runs from gunfire this close (m) and from a gun aimed at him within <see cref="AimReach"/> m, the line
        /// passing <see cref="AimWidth"/> m from him.</summary>
        public const double HearGunfire = 40, AimReach = 35, AimWidth = 1.6;
        /// <summary>A rival that found no lane is asked again this often (s).</summary>
        public const float RivalRetry = 1f;
        /// <summary>A follow contact's walking pace (m/s): a brisk walk the player keeps up with on foot.</summary>
        public const double ContactPace = 1.35;

        /// <summary>The session's parts the cast reads, each asked when needed (a tier change makes a new crowd): the player's
        /// feet (engine), the wanted level, down, being busted, the gun's aim, the camera (a rival spawns out of its view), the traffic,
        /// a car wrecked (by id), and what a retry does first (the police stood down). Set by <see cref="Attach"/>; a test sets its own.</summary>
        public Func<Vector3?> Feet;
        public Func<WantedLevel> Wanted;
        public Func<bool> Down, Busting;
        public Func<Ray?> Aim;
        public Func<Camera> View;
        public Func<TrafficRunner> Traffic;
        public Func<string, bool> Wrecked;
        public Action Restored;
        MissionWalkers walkers;
        MissionRival rival;
        int actor;
        string actorLabel;
        bool guard, wantRival, arrested;
        float rivalAt;
        double lastX, lastZ;
        bool lastSet;

        /// <summary>The walkers (for the smoke and tests).</summary>
        public MissionWalkers Walkers => walkers;
        /// <summary>The rival car (for the smoke and tests).</summary>
        public MissionRival Rival => rival;
        /// <summary>The objective's walker handle (0: none).</summary>
        public int Actor => actor;

        /// <summary>A cast on <paramref name="host"/> whose walkers come from <paramref name="crowd"/> (the rest: its delegates).</summary>
        public static SessionCast Create(GameObject host, Func<CrowdDirector> crowd)
        {
            var cast = host.AddComponent<SessionCast>();
            cast.walkers = new MissionWalkers(crowd);
            return cast;
        }

        /// <summary>The play session's cast: its crowd, traffic, wrecks, wanted level, police, vitals and camera.</summary>
        public static SessionCast Attach(PlaySession s)
        {
            var cast = Create(s.gameObject, () => s.Crowd);
            cast.Feet = () => s.Motor != null ? s.Motor.transform.position : (Vector3?)null;
            cast.Wanted = () => s.Crime != null ? s.Crime.Level : null;
            cast.Down = () => s.Vitals.Dead || s.Downed != null && s.Downed.Down;
            cast.Busting = () => s.Police != null && s.Police.Busting;
            cast.Aim = () => s.Crime != null && s.Crime.Aim != null ? s.Crime.Aim() : null;
            cast.View = () => s.City != null ? s.City.Cam : null;
            cast.Traffic = () => s.Runner;
            cast.Wrecked = id => s.Wrecks != null && s.Wrecks.Dead(id);
            cast.Restored = () =>
            {
                if (s.Police != null) s.Police.StandDown();
                else s.Crime?.Level.Clear();
            };
            return cast;
        }

        /// <summary>Busted counts for the objective that was running, even once the busted screen is over (until the next objective).</summary>
        public void OnBusted(int fine) => arrested = true;

        // ---- IMissionCast -----------------------------------------------------------------------------------------------------------

        public string Refusal(MissionDefinition mission) => null;

        public void Enter(MissionDefinition mission, ObjectiveDefinition objective, int index, bool retry, CastPlaces places)
        {
            arrested = false;
            var me = places.Player;
            if (!string.IsNullOrEmpty(objective.Actor) && places.At is JsPoint at)
            {
                guard = objective.Type == ObjectiveTypes.Eliminate;
                if (guard)
                {
                    // the guard stands his post at the anchor, facing the way the player comes
                    actor = walkers.Spawn(MissionWalkerRole.Guard, at.X, at.Z, me.X, me.Z);
                    actorLabel = "the " + objective.Actor;
                }
                else
                {
                    // the contact sets off from where the player met her to the objective's corner
                    var from = places.From ?? me;
                    var to = places.Goal ?? at;
                    actor = walkers.Spawn(MissionWalkerRole.Contact, from.X, from.Z, to.X, to.Z, to.X, to.Z, ContactPace);
                    actorLabel = FirstName(mission.Contact) ?? "the " + objective.Actor;
                }
            }
            if (objective.Rival)
            {
                wantRival = true;
                rivalAt = 0f;
                TryRival(me);
            }
        }

        public void Alarm(int stars)
        {
            var level = Wanted?.Invoke();
            var feet = Feet?.Invoke();
            if (level == null || !feet.HasValue) return;
            level.Witnessed(Crimes.StoreRobbery, CrimeReporter.Js(feet.Value), Time.time, atLeastStars: stars, officer: "mission-alarm");
        }

        public void Clear()
        {
            walkers?.ReleaseAll();
            rival?.Remove();
            actor = 0;
            actorLabel = null;
            guard = wantRival = false;
        }

        public CastFacts Facts()
        {
            var level = Wanted?.Invoke();
            var f = new CastFacts
            {
                Dead = Down != null && Down(),
                Arrested = arrested || Busting != null && Busting(),
                Stars = level != null ? level.Stars : 0,
            };
            if (actor != 0 && walkers.State(actor, out var w))
            {
                // placed (or killed): until the crowd has placed it, it is pending
                bool spawned = w.Present || !w.Alive;
                f.Actor = new CastMember
                {
                    Spawned = spawned, Present = w.Present, Alive = w.Alive,
                    Fleeing = w.Fleeing, Arrived = w.Arrived, Position = new JsPoint(w.X, 0, w.Z), Label = actorLabel,
                };
            }
            if (rival != null && rival.Id != null)
                f.Car = new CastMember
                {
                    Spawned = true, Present = rival.Present, Alive = rival.Alive, Arrived = rival.Arrived,
                    Position = new JsPoint(rival.X, 0, rival.Z), Label = "the rival",
                };
            return f;
        }

        // ---- IMissionCheckpoint ---------------------------------------------------------------------------------------------------

        sealed class Point { }

        public object Capture() => new Point();

        /// <summary>A retry starts clean: no stars, the police stood down (the browser's restore clears the wanted level).</summary>
        public void Restore(object snapshot)
        {
            if (Restored != null) Restored();
            else Wanted?.Invoke()?.Clear();
        }

        // ---- the frame ------------------------------------------------------------------------------------------------------------

        /// <summary>Lane shooting's report: a guard within earshot of a shot runs from the player.</summary>
        public void Shot(ShotReport shot)
        {
            if (!guard || actor == 0 || !walkers.State(actor, out var w) || !w.Present || !w.Alive) return;
            var o = CrimeReporter.Js(shot.Origin);
            var e = CrimeReporter.Js(shot.FirstEnd);
            if (Flat(o.X, o.Z, w.X, w.Z) < HearGunfire || Flat(e.X, e.Z, w.X, w.Z) < HearGunfire * 0.5) walkers.RunFrom(actor, true);
        }

        void Update()
        {
            var feet = Feet?.Invoke();
            if (!feet.HasValue) return;
            var me = CrimeReporter.Js(feet.Value);
            float dt = Time.deltaTime;
            double hx = 0, hz = 0, speed = 0;
            if (lastSet && dt > 0f)
            {
                hx = me.X - lastX; hz = me.Z - lastZ;
                speed = Math.Sqrt(hx * hx + hz * hz) / dt;
            }
            lastX = me.X; lastZ = me.Z; lastSet = true;
            OpenCity.Smoke.StallWatch.Main = "cast: walkers";
            walkers?.Tick(me.X, me.Z);
            OpenCity.Smoke.StallWatch.Main = "cast: rival";
            var runner = Traffic?.Invoke();
            if (rival == null && runner != null)
            {
                rival = new MissionRival(runner)
                {
                    Wrecked = id => Wrecked != null && Wrecked(id),
                    InView = InView,
                };
            }
            if (rival != null)
            {
                if (wantRival && rival.Id == null && Time.time >= rivalAt) TryRival(new JsPoint(me.X, me.Y, me.Z));
                rival.Tick(dt, me.X, me.Z, hx, hz, speed);
            }
            if (guard && actor != 0) WatchAim(me);
            OpenCity.Smoke.StallWatch.Main = "cast: done";
        }

        void TryRival(JsPoint me)
        {
            if (rival == null) return;
            if (!rival.Chase(me.X, me.Z)) rivalAt = Time.time + RivalRetry;
        }

        /// <summary>A gun aimed at the guard close by: he runs.</summary>
        void WatchAim(WantedPoint me)
        {
            var ray = Aim?.Invoke();
            if (!(ray is Ray r) || !walkers.State(actor, out var w) || !w.Present || !w.Alive || w.Fleeing) return;
            if (Flat(me.X, me.Z, w.X, w.Z) > AimReach) return;
            var o = CrimeReporter.Js(r.origin);
            var ahead = CrimeReporter.Js(r.origin + r.direction * 10f);
            double dx = ahead.X - o.X, dz = ahead.Z - o.Z, len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6) return;
            dx /= len; dz /= len;
            double px = w.X - o.X, pz = w.Z - o.Z, along = px * dx + pz * dz;
            if (along <= 0) return;
            double side = Math.Abs(px * dz - pz * dx);
            if (side < AimWidth) walkers.RunFrom(actor, true);
        }

        bool InView(double x, double z)
        {
            var cam = View?.Invoke();
            if (cam == null) return false;
            var p = CrimeReporter.Engine(new WantedPoint(x, 1, z));
            var v = cam.WorldToViewportPoint(p);
            return v.z > 0 && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f && v.z < 220f;
        }

        static double Flat(double ax, double az, double bx, double bz) { double dx = ax - bx, dz = az - bz; return Math.Sqrt(dx * dx + dz * dz); }

        static string FirstName(string contact)
        {
            if (string.IsNullOrWhiteSpace(contact)) return null;
            int space = contact.IndexOf(' ');
            return space > 0 ? contact.Substring(0, space) : contact;
        }

        void OnDestroy()
        {
            Clear();
        }
    }
}
