using System.Collections.Generic;
using GameSystems.Crowd;
using OpenCity.Crowd;
using OpenCity.Vehicles;
using UnityEngine;
using CrowdLook = GameSystems.Crowd.Look;
using TrafficCatalog = OpenCity.Traffic.CarCatalog;

namespace OpenCity.Session
{
    /// <summary>
    /// The session's street for <see cref="CarJack"/>: the traffic cars of the session's <see cref="Traffic.TrafficRunner"/> (their model
    /// and paint as the traffic draws them), and the crowd, which lends a rig of one of its casts to play the driver and takes him
    /// in as a walker who runs (<see cref="CrowdDirector.Join"/>), in the same look.
    /// </summary>
    public sealed class StreetJack : CarJack.IStreet
    {
        /// <summary>The pulled-out body stays this long after its walker is asked for (s): the crowd draws him from the next tick.</summary>
        public const float HandOverSeconds = 0.12f;

        readonly PlaySession session;
        int drivers;
        /// <summary>Who the next driver is for the wanted level (null: the carjack's victim, "jack:" and the stolen car's id).</summary>
        public System.Func<string> VictimFor;

        public StreetJack(PlaySession session) => this.session = session;

        /// <summary>Whether the last car <see cref="Take"/> took out of the traffic was a police car (its light bar goes with it).</summary>
        public bool TookPolice { get; private set; }

        /// <summary>
        /// A police car's light bar on a stolen car: the traffic's own bar mesh for the police model, set on the roof of the player car's
        /// model (fitted to its renderers, whatever frame the two meshes have), lights off as on a parked unit. Null without the mesh.
        /// </summary>
        public static GameObject FitLightBar(PlayerCar car)
        {
            if (car == null || car.Model == null) return null;
            var mesh = OpenCity.Traffic.TrafficMeshes.LightBar(TrafficCatalog.PoliceModel);
            if (mesh == null) return null;
            bool any = false;
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            Matrix4x4 toModel = car.Model.worldToLocalMatrix;
            foreach (var mf in car.Model.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toModel * mf.transform.localToWorldMatrix;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 c = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? 1 : -1, (k & 2) == 0 ? 1 : -1, (k & 4) == 0 ? 1 : -1)));
                    lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c); any = true;
                }
            }
            if (!any) return null;
            var go = new GameObject("LightBar");
            go.transform.SetParent(car.Model, false);
            // the bar mesh stands on its car's roof at a twentieth of the half length behind the middle: the same spot on this roof
            Bounds bar = mesh.bounds;
            float midZ = (lo.z + hi.z) * 0.5f, halfZ = (hi.z - lo.z) * 0.5f;
            go.transform.localPosition = new Vector3((lo.x + hi.x) * 0.5f - bar.center.x, hi.y - bar.min.y, midZ - halfZ * 0.05f - bar.center.z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = OpenCity.Traffic.TrafficMeshes.CarMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.SetShaderUserValue(0u);
            return go;
        }

        sealed class Who
        {
            public int Cast;
            public CrowdLook Look;
            /// <summary>Who he is for the wanted level: "jack:" and the stolen car's id (the victim id CrimeReporter.Carjack gets).</summary>
            public string Id;
        }

        /// <summary>The pulled-out driver's id for the crowd and the witnesses (PlaySession reports the carjack with it).</summary>
        public static string VictimId(string carId) => carId == null ? null : "jack:" + carId;

        public void Near(Vector3 at, float radius, List<CarJack.TrafficCar> into)
        {
            var runner = session.Runner;
            if (runner == null || runner.Traffic == null) return;
            Vector2 me = session.City.Js(at);
            foreach (var car in runner.Traffic.Cars)
            {
                double dx = car.Pose.X - me.x, dz = car.Pose.Z - me.y;
                if (dx * dx + dz * dz > radius * radius) continue;
                // a police car only once its crew was killed (it stands empty); one with an officer in it, or out of it, is theirs
                bool empty = false;
                if (TrafficCatalog.IsPolice(car.Role) && !EmptyPolice(car.Id, out empty)) continue;
                runner.EnginePose(car, out Vector3 p, out Quaternion r);
                var c = Describe(car, p, r);
                c.Empty = empty;
                into.Add(c);
            }
        }

        /// <summary>Whether police car <paramref name="id"/> may be taken: only a unit whose whole crew fell (lane playtest-fix).</summary>
        bool EmptyPolice(string id, out bool empty)
        {
            var unit = session.Police != null && session.Police.Force != null ? session.Police.Force.Unit(id) : null;
            empty = unit != null && unit.Abandoned;
            return empty;
        }

        static CarJack.TrafficCar Describe(GameSystems.Traffic.TrafficCar car, Vector3 p, Quaternion r) => new CarJack.TrafficCar
        {
            Id = car.Id,
            Model = TrafficCatalog.Models[TrafficCatalog.ModelOf(car.Id, car.Role)],
            Paint = TrafficCatalog.PaintHex[TrafficCatalog.PaintOf(car.Paint, car.Role)],
            Position = p,
            Rotation = r,
            Speed = (float)car.Speed,
        };

        public bool Take(string id, out CarJack.TrafficCar taken)
        {
            taken = default;
            var runner = session.Runner;
            var car = runner?.Traffic?.Get(id);
            TookPolice = false;
            if (car == null) return false;
            var described = Describe(car, default, default);
            // whether an emptied police car (no driver to seat); which police cars may be stolen is Near's to say (a crewed one never
            // is a candidate): CarWrecks takes a blown-up police car through here too, crew or not, to leave its burning wreck
            if (TrafficCatalog.IsPolice(car.Role)) { EmptyPolice(id, out bool empty); described.Empty = empty; }
            if (!runner.Take(id, out Vector3 p, out Quaternion r, out double speed)) return false;
            described.Position = p;
            described.Rotation = r;
            described.Speed = (float)speed;
            taken = described;
            TookPolice = TrafficCatalog.IsPolice(car.Role);
            return true;
        }

        public GameObject Driver(out object who)
        {
            who = null;
            var crowd = session.Crowd;
            if (crowd == null || crowd.Rigs == null || !crowd.Rigs.Ready) return null;
            int n = ++drivers;
            int cast = (int)((uint)(n * 2654435761u) % CrowdRigs.Casts);
            var look = Looks.LookFor("carjack-" + n, 0, Looks.PedestrianCast[cast], crowd.seed);
            var body = crowd.Extra("Carjacked driver " + n, cast, look);
            if (body == null) return null;
            who = new Who { Cast = cast, Look = look, Id = VictimFor != null ? VictimFor() : VictimId(session.Jack != null ? session.Jack.StolenId : null) };
            return body.gameObject;
        }

        public void Joins(GameObject body, object who, Vector3 feet, float yaw, Vector3 from)
        {
            var w = who as Who;
            var crowd = session.Crowd;
            if (crowd != null && crowd.Running && w != null)
            {
                Vector2 at = session.City.Js(feet), away = session.City.Js(from);
                crowd.Join(new CrowdDirector.Joiner { X = at.x, Y = feet.y, Z = at.y, FromX = away.x, FromZ = away.y, Cast = w.Cast, Look = w.Look, Id = w.Id });
                Object.Destroy(body, HandOverSeconds);
            }
            else Object.Destroy(body);
        }
    }
}
