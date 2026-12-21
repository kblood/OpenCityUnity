using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenCity.CityData
{
    /// <summary>Who makes a kind's collider.</summary>
    public enum BodyMaker
    {
        /// <summary>Nobody: the row says why.</summary>
        None,
        /// <summary>The tile import (CityMeshBuilder): static mesh colliders saved with the tile scene.</summary>
        TileImport,
        /// <summary>TileTrunks / TileDoors: static colliders built when a tile's look is adopted.</summary>
        TileAdopted,
        /// <summary>StreetSmash: a pooled collider, only near a car, a ridden bike or the player on foot (by design, for speed).</summary>
        Smash,
        /// <summary>The component that places it.</summary>
        Own,
    }

    /// <summary>One kind of thing that stands in the city.</summary>
    public sealed class WorldObject
    {
        public string Name;
        public BodyMaker Maker;
        /// <summary>The collider's shape in words (null: it has none, and <see cref="Why"/> says why).</summary>
        public string Shape;
        /// <summary>Why it has no body, or why something passes it.</summary>
        public string Why;
        /// <summary>The Unity layer of its collider (PhysicsLayers; 0 default, 2 Ignore Raycast).</summary>
        public int Layer;
        /// <summary>Its collider stops the player's vehicles; the player on foot.</summary>
        public bool Car, Walker;
        /// <summary>The crowd's walkers steer round it (CrowdCity solids or StreetSolids).</summary>
        public bool Crowd;
        /// <summary>Traffic and police cars drive a lane graph and meet no collider: every lane must keep clear of it.</summary>
        public bool Traffic;
        /// <summary>The GameSystems SmashKind it breaks as (null: it does not break, or it is not a street prop).</summary>
        public string Smash;
        /// <summary>The source files (no extension) that place it at runtime; empty for what the tile export places.</summary>
        public string[] PlacedBy = Array.Empty<string>();
        public bool Solid => Shape != null;
        public override string ToString() => Name;
    }

    /// <summary>
    /// The one list of what stands in the city and what its body is: a shape, or the reason it has none. Nothing here builds a
    /// collider; <see cref="WorldObject.Maker"/> names the system that does. The tile import, the crowd, StreetSmash and the look
    /// kit look their kinds up here, so a kind nobody listed is an error that names it, and WorldObjectTests walks the city and
    /// fails on a kind without a row or a solid thing without its collider. To add an object: README, "Adding a world object".
    /// </summary>
    public static class WorldObjects
    {
        const int Default = 0, IgnoreRaycast = 2, Vehicle = 8, StreetSolid = 9;

        static WorldObject Prop(string name, string shape, string smash) => new WorldObject
        { Name = name, Maker = BodyMaker.Smash, Shape = shape, Layer = IgnoreRaycast, Car = true, Walker = true, Crowd = true, Traffic = true, Smash = smash };
        static WorldObject Tile(string name, string shape, bool crowd = true) => new WorldObject
        { Name = name, Maker = BodyMaker.TileImport, Shape = shape, Layer = Default, Car = true, Walker = true, Crowd = crowd, Traffic = true };
        static WorldObject None(string name, string why, params string[] placedBy) => new WorldObject { Name = name, Why = why, PlacedBy = placedBy };
        static WorldObject Own(string name, string shape, int layer, params string[] placedBy) => new WorldObject
        { Name = name, Maker = BodyMaker.Own, Shape = shape, Layer = layer, Car = true, Walker = true, PlacedBy = placedBy };

        public static readonly IReadOnlyList<WorldObject> All = new[]
        {
            // the tile export's street furniture
            Prop("lamp", "capsule", "Lamp"),
            Prop("hydrant", "capsule", "Hydrant"),
            Prop("bin", "box", "Bin"),
            Prop("bench", "box", "Bench"),
            Prop("signal pole", "capsule, never breaks", "SignalPole"),
            new WorldObject { Name = "tree", Maker = BodyMaker.TileAdopted, Shape = "capsule round the trunk; the crown is open", Layer = StreetSolid, Car = true, Walker = true, Crowd = true, Traffic = true },

            // the tile export's boxes
            Tile("structure", "the box itself (buildings, walls, shelter glass, panels)"),
            Tile("stop pole", "the box itself"),
            Tile("stop bench", "a box from the seat down to the pavement"),
            Tile("lounger", "a box down to the ground", crowd: false),
            Tile("parasol pole", "the box itself", crowd: false),
            Tile("drawn door", "the box itself: the safehouse garage's front door, which never opens", crowd: false),
            new WorldObject { Name = "shelter roof", Maker = BodyMaker.TileImport, Shape = "the plate itself, over head height", Layer = IgnoreRaycast, Car = true, Walker = true,
                Why = "the crowd and the lanes pass under it" },
            None("stop sign plate", "a plate on the stop pole, inside the pole's reach"),
            None("bench frame", "the thin legs and arm rests of a stop bench, which has its own body"),
            None("quay ladder", "5 cm hoops over the quay's edge; a body there would close the way up out of the water"),
            None("barrier arm", "always drawn down, and it is the car park's only way in: a body would shut the car park"),
            None("door fitting", "handles, frames and ribs on a door; the door row is the body"),
            None("stair trim", "the treads and side strings of a stair, on and beside its solid ramp"),
            None("stair rail", "a 5 cm post on a stair's edge; a body there catches the walker on the stair"),
            None("shop window display", "behind the solid shop window"),

            // doors (the look stub's)
            new WorldObject { Name = "shut door", Maker = BodyMaker.TileAdopted, Shape = "the door's box", Layer = Default, Car = true, Walker = true,
                Why = "the crowd and the lanes never go to a door" },
            None("glass door", "it opens for whoever comes near (LookDoor), so there is never a shut leaf to meet"),

            // placed at runtime, solid
            new WorldObject { Name = "walk signal", Maker = BodyMaker.Own, Shape = "capsule round the pole", Layer = StreetSolid, Car = true, Walker = true, Crowd = true, Traffic = true,
                PlacedBy = new[] { "PedestrianHeads" } },
            new WorldObject { Name = "garage", Maker = BodyMaker.Own, Shape = "walls and the shut door", Layer = Default, Car = true, Walker = true, PlacedBy = new[] { "GarageBuilding" },
                Why = "the roof has none, so the ground ray reaches the floor; nor has the head over the door (2.45 m up): the box truck he can own and store is 3.4 m tall" },
            Own("dealer", "booth walls, flag poles, sign posts and the sign board; paint, pennants and trim have none", Default, "CarDealerHost"),
            Own("city edge", "a wall 60 m high", IgnoreRaycast, "CityEdge"),
            new WorldObject { Name = "parked car", Maker = BodyMaker.Own, Shape = "box, until it wakes as a car", Layer = Vehicle, Car = true, Walker = true, Crowd = true, Traffic = true, PlacedBy = new[] { "ParkedCars" } },
            Own("car", "the model's own colliders", Vehicle, "PlayerCar", "CarTyres", "StreetJack"),
            Own("bike", "two boxes", Vehicle, "PlayerBike"),
            Own("traffic or police car", "a moving box near the player", Vehicle, "TrafficRunner"),
            Own("knocked prop", "the loose piece of a broken prop", IgnoreRaycast, "StreetSmash", "StreetSmash.Pieces"),
            Own("body on the ground", "a capsule or sphere per limb", IgnoreRaycast, "Ragdoll", "BikeRider"),

            // placed at runtime, no body
            None("signal head", "over head height, on the signal pole", "SignalHeads"),
            None("person", "people are kept apart by the crowd's spacing and hit by the car's own test, not by colliders", "CrowdFar", "CrowdRigs", "CrowdMerge", "CrowdCloth", "PoliceHost", "PlayerSpawn"),
            None("thing in a hand or on a body", "carried", "PlayerWeapons", "PoliceHost.Combat", "OfficerUniform", "WitnessGestures"),
            None("street mark", "paint and light on the ground: walked and driven over", "StreetMarks", "ShopHost", "PlaySession.Dealer", "MissionMarkers", "CallMarkers", "SessionGps"),
            None("pickup", "taken by walking into it", "AmmoPickups", "CashPickups"),
            None("spike strip", "driven over: it cuts the tyres (SpikeCheck)", "PoliceHost.Roadblock"),
            None("helicopter", "in the air, out of reach", "PoliceHelicopter"),
            None("effect", "flashes, stains, glass and light", "ShotEffects", "CarBreakIn", "CityLight"),
            None("sky and far city", "beyond the city edge", "CloudLayer", "FarField"),
            None("look mesh", "the drawing of what the tile export placed; its rows above are the bodies", "LookKit", "TreeKit"),
        };

        static readonly Dictionary<string, WorldObject> byName = All.ToDictionary(k => k.Name, StringComparer.Ordinal);

        /// <summary>The row of <paramref name="name"/>; an unknown name is an error that says what to do.</summary>
        public static WorldObject Of(string name, string where = null) =>
            name != null && byName.TryGetValue(name, out var kind) ? kind : throw Unknown($"'{name ?? "(none)"}'", where);

        /// <summary>The kinds of the look stub's prop rows by their code (LookStub.propKinds).</summary>
        static readonly string[] StubProps = { "lamp", "hydrant", "bin", "bench" };

        /// <summary>The row of a look stub prop code. 0 is a lamp: its body comes from the stub's lamp rows, the prop row is the same lamp again.</summary>
        public static WorldObject OfStubProp(int code, string where = null) =>
            code >= 0 && code < StubProps.Length ? byName[StubProps[code]] : throw Unknown($"look stub prop code {code}", where);

        static KeyNotFoundException Unknown(string what, string where) => new KeyNotFoundException(
            $"world object {what}{(where != null ? " at " + where : "")} is not in the catalogue: add a row to WorldObjects.All with its body, or the reason it has none");

        // ---- the export's boxes that are drawn but not flagged solid ----

        /// <summary>What a car's bumper or a walker's body can meet over the pavement (m).</summary>
        public const double ReachLow = 0.45, ReachHigh = 1.95;

        /// <summary>A box shape of the export that is a kind of its own: width, height, depth (NaN: any) and the kind.</summary>
        static readonly (double W, double H, double D, string Kind)[] Shapes =
        {
            (0.08, 2.95, 0.08, "stop pole"), (0.06, 0.42, 0.30, "stop sign plate"),
            (0.10, 0.04, 1.90, "stop bench"), (0.34, 0.03, 0.05, "bench frame"), (0.05, 0.42, 0.05, "bench frame"),
            (0.70, 0.35, 1.90, "lounger"), (0.07, 2.40, 0.07, "parasol pole"), (0.95, 2.12, 0.06, "drawn door"),
            (0.05, 4.25, 0.05, "quay ladder"), (0.05, 0.85, 0.05, "quay ladder"), (0.50, 0.05, 0.05, "quay ladder"), (0.05, 0.05, 0.50, "quay ladder"),
            (3.00, 0.10, 0.10, "barrier arm"), (0.40, 0.10, 0.10, "barrier arm"),
            (0.04, 0.60, 0.12, "door fitting"), (0.12, 0.60, 0.04, "door fitting"),
            (1.20, 0.03, 0.10, "stair trim"), (1.20, 0.03, 0.16, "stair trim"), (0.14, 0.30, 8.49, "stair trim"), (0.05, 1.00, 0.05, "stair rail"),
            (0.86, 1.40, 0.04, "shop window display"), (2.50, 1.50, 0.04, "shop window display"),
        };

        /// <summary>The kind of a box of the export: solid boxes are structures; a drawn one by its shape. Null: no row for that shape,
        /// which is an error only where nothing solid covers it (WorldObjectTests; most such boxes are trim on a wall).</summary>
        public static WorldObject OfBox(in BoxRow b)
        {
            if (b.IsSolid) return byName["structure"];
            if (b.IsHidden) return null;
            if (CityMeshBuilder.IsShelterRoof(b)) return byName["shelter roof"];
            foreach (var s in Shapes)
                if (Is(b.Width, s.W) && Is(b.Height, s.H) && Is(b.Depth, s.D)) return byName[s.Kind];
            return null;
        }

        static bool Is(double v, double want) => Math.Abs(v - want) < 0.006;

        /// <summary>
        /// The body the tile import gives <paramref name="b"/>: the box itself for a solid one and for the drawn kinds that have a row
        /// with a body; a seat's body goes down to <paramref name="ground"/>. False: the box is only drawn.
        /// </summary>
        public static bool TileBody(in BoxRow b, double ground, out BoxRow body)
        {
            body = b;
            if (b.IsSolid) return true;
            var kind = OfBox(b);
            if (kind == null || kind.Maker != BodyMaker.TileImport || kind.Layer != Default) return false;
            if (kind.Name == "stop bench" || kind.Name == "lounger")
            {
                double top = b.Y + b.Height / 2;
                if (top - ground > 0.1) { body.Height = top - ground; body.Y = ground + body.Height / 2; }
            }
            return true;
        }
    }
}
