# Melee (BACKLOG 49): state at the pause, 2026-12-22

Branch `lane/melee` (worktree temp/melee), kit branch `lane/melee-poses` in GameSystems (worktree temp/gs-melee, bada428). Nothing
is playable yet, and nothing here has run in Unity: the kit has dotnet tests, the Unity code has only been compiled outside it.
Delete this file when the feature lands.

## Written
- Kit `com.gamesystems.melee` 0.2.0 (not tagged, not on GameSystems main): `MeleeClip`/`MeleePoses` (stances, guards, cover, stagger,
  jab, cross, hook, kick, gun butt, takedown, hold, dodge, bat and crowbar swings, getting up), `MoveSet.Bat`, `MoveSet.Crowbar`.
- `Runtime/Melee/FighterRig.cs` (pose to humanoid bones, blow aimed at a contact point, hands kept out of bodies, flinch springs,
  blend out of a ragdoll) and `FighterFeet.cs` (feet planted in the world). Never seen on a body yet: judge them first.
- `kits.lock.json` pins the kit **branch** commit and also moved crowd 0.3.16, saves 0.3.1, vehicles 0.10.0, weather 0.4.0 (GameSystems
  main at the time). `fetch-kits.mjs --update` drops every package not named: name all of them.

## Left, in this order
1. Pose sheet: an EditMode test that puts a real arena pair on the player and crowd prefabs, `BakeMesh` + a small CPU rasteriser to PNG
   (unity-run has no graphics). Fix or leave out moves that look bad. Check that `avatar.humanDescription.skeleton` is filled in IL2CPP.
2. `MeleeWorld` (`IMeleeWorld` with physics rays, never people), a fighter wrapper, `MeleeDirector` (order ~505): poses and input in,
   `arena.Tick`, events out, rigs in LateUpdate. The kit has no step-in: the host closes to `clip.Standoff` during the wind-up.
   A dodge to the left mirrors the lean. Origin shift and `SetTier` (which recreates the crowd) must be handled.
3. `CrowdDamage` partial: take a walker and its rig for a fight, share its `HitReaction` as `FighterSetup.SharedReaction`, hit shape for
   shots, cars, ragdoll for the living and back up, `HandBack`. Mark melee reports so `PlaySession.OnHurt` does not report twice.
4. `PlayerMotor`: facing, step-in/dodge velocity, speed cap, no jump during a move, standing fighters block the player.
5. Weapons: slots 4 and 5 (bat.glb "Ash Bat", crowbar.glb "Pry Bar", CC0, GameSystems export/weapons) skip the gun pose and aim;
   importer needs one ledger entry per licence; HUD, saves and the wheel tests assume three slots.
6. People by archetype (commuter reports, student flees, regular fights back, shopper covers and pays), help for a victim, crowd alarm,
   police through a `PoliceHost` partial, crime from the kit's Assault events, generated sounds, fighters per tier 4/3/2/1.
7. Tests, README controls, asset ledger; merge the kit to GameSystems main, tag v0.2.0, re-pin; lane gate.

## Decided
- Keys (rebindable): light = `fire` with empty hands or a melee weapon, heavy `V` / LB+RT (gun butt with a gun), block hold `Ctrl` / RB
  (also aim when in a fight), dodge `C` / LB+A, takedown and hold `X` / LB+B, next target `Tab` / LB+R3, bat `4`, crowbar `5`.
  `H`, `U` are left for street-reactions, `T` / LB+d-pad left is the phone's. BACKLOG 91 wants 4/5/6 for social verbs: a clash to settle.
- Fists and holds never kill (long knock-out); bat and crowbar can. Self-defence is no crime when the other struck first, until a deadly
  weapon is used or the person is down or fleeing. Hold from behind keeps 12 s down; blows go at the locked target.
- Unarmed aim still draws the last gun outside a fight.
