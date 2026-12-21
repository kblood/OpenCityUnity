using UnityEngine;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane world-signs: the lettering on the city's signs (<see cref="WorldSigns"/>).</summary>
        public WorldSigns Signs { get; private set; }

        /// <summary>The shop fascias and the police stations lettered from the data; before the garages and the lot, which letter their own boards.</summary>
        void StartSigns()
        {
            Signs = WorldSigns.Create(transform);
            Signs.Engine = (x, y, z) => City.Engine(x, y, z);
            Signs.Rooted = RootInCity;
            Signs.Eye = () => City.Cam != null ? City.Cam.transform.position : (Vector3?)null;
            Signs.Build();
        }
    }
}
