using System.Collections.Generic;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The session's street for <see cref="DriverReactions"/> (BACKLOG 12): the carjack's street (<see cref="StreetJack"/>: the traffic
    /// cars, a crowd body for the driver, the crowd taking him in) with the driver as "driver:" and the car's id, plus the traffic's
    /// flee (<see cref="Traffic.TrafficRunner.Flee"/>), a car going back into the traffic with its own id and paint
    /// (<see cref="Traffic.TrafficRunner.Put"/>), and the drivers' calls through the session's <see cref="Wanted.CrimeReporter"/>.
    /// </summary>
    public sealed class StreetDrivers : DriverReactions.IStreet
    {
        readonly PlaySession session;
        readonly StreetJack street;
        readonly Dictionary<string, double> paints = new Dictionary<string, double>();
        string taking;

        public StreetDrivers(PlaySession session)
        {
            this.session = session;
            street = new StreetJack(session) { VictimFor = () => DriverReactions.VictimId(taking) };
        }

        readonly List<CarJack.TrafficCar> found = new List<CarJack.TrafficCar>();

        /// <summary>The civilian cars driving within <paramref name="radius"/> m (not the police, not a roadblock, not one being abandoned).</summary>
        public void Near(Vector3 at, float radius, List<CarJack.TrafficCar> into)
        {
            var traffic = session.Runner?.Traffic;
            if (traffic == null) return;
            found.Clear();
            street.Near(at, radius, found);
            foreach (var c in found)
            {
                var car = traffic.Get(c.Id);
                if (car != null && car.Role == "civilian" && !car.Stationary && !car.Abandoning) into.Add(c);
            }
        }

        public bool Take(string id, out CarJack.TrafficCar car)
        {
            var traffic = session.Runner?.Traffic?.Get(id);
            if (traffic != null) paints[id] = traffic.Paint;
            taking = id;
            return street.Take(id, out car);
        }

        public GameObject Driver(out object who) => street.Driver(out who);

        public void Joins(GameObject body, object who, Vector3 feet, float yaw, Vector3 from) => street.Joins(body, who, feet, yaw, from);

        public bool Flee(string id, float seconds, bool reckless) => session.Runner != null && session.Runner.Flee(id, seconds, reckless);

        public bool Return(string id, PlayerCar car)
        {
            if (session.Runner == null || car == null || car.Model == null) return false;
            paints.TryGetValue(id, out double paint);
            float speed = car.Rig?.Body != null ? car.Rig.Body.linearVelocity.magnitude : 0f;
            if (session.Runner.Put(id, car.Model.position, car.Model.rotation, paint, speed) == null) return false;
            paints.Remove(id);
            return true;
        }

        public void Report(string kind, Vector3 at, string victim, PlayerCar car)
        {
            var crime = session.Crime;
            if (crime == null) return;
            if (kind == DriverReactions.CarjackKind) crime.Carjack(at, victim, session.Describe(car));
            else crime.Report(kind, at, victim);
        }
    }
}
