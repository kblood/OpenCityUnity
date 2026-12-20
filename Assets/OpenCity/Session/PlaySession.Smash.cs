using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane smash-props (BACKLOG 85): the street furniture a car knocks down (<see cref="StreetSmash"/>).</summary>
        public StreetSmash Smash { get; private set; }

        /// <summary>The city's lamps, hydrants, bins and benches break under a fast car, the signal poles stop it; the tier sets the
        /// debris and water budgets by itself (it follows QualityTiers.Current), and a broken prop comes back out of sight.</summary>
        void StartSmash()
        {
            var go = new GameObject("Street smash");
            // a root of the city's scene, so an origin shift moves its colliders, pieces and spray with the street (the session
            // itself is DontDestroyOnLoad, which the origin leaves alone unless it lives there too)
            var scene = City.Origin != null ? City.Origin.gameObject.scene : default;
            if (scene.IsValid() && scene.isLoaded && scene.name != "DontDestroyOnLoad") SceneManager.MoveGameObjectToScene(go, scene);
            Smash = go.AddComponent<StreetSmash>();
            Smash.View = () => City.Cam != null ? City.Cam : Camera.main;
            Smash.Attach(City.Look);
        }
    }
}
