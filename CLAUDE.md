# We Ball

2D level-based co-op platformer where every player is a ball. Uses Netcode for GameObjects over Unity Relay, with a
find-a-match queue on Unity Lobby (no join codes).
Unity 6000.3.24f1, URP 2D, new Input System only. Flow: Connect (Find Match) → Level 1 → everyone readies up → next level.

## Non-obvious decisions

- **Never generate GameObjects from code** (no generator scripts, no runtime-built UI or levels). Put objects directly
  in scenes. **Prefabs only for things spawned at runtime** (currently just `Assets/Prefabs/Player.prefab`), not for
  one-off scene objects like cameras, menus, or level blocks.
  For editor edits via the CLI, use `run_script` (a static class in a .cs file). `eval` doesn't support `using` directives.
- **Levels** are one scene each, listed in play order in `SceneNames.Levels` (and Build Settings). After the last one it loops to
  the first. A match starts straight in the first level. The Lobby scene and save slots are unused until saving comes back.
- A level needs a `GoalPlatform` (its bar fills while every connected player dances on it, and drains otherwise; the server decides), a
  `Level Complete Menu` (loads the next level once everyone is ready), a `Player Spawner`, a `Pause Menu`, and a camera whose
  `CameraFollow.bounds` stops it from showing anything outside the level. Make the floor and outer walls thick enough (half a
  screen past each end) that the bounds don't stop the camera from following a player near the ends.
- `Goal Platform` and `Level Complete Menu` (each level) and `Lobby Menu` are in-scene NetworkObjects. After adding or changing one,
  save the scene, then re-save it so its `GlobalObjectIdHash` is valid and unique.
- **Relay uses `wss` + `UseWebSockets` on all platforms**, so WebGL (itch.io) works and web and desktop players can mix. Don't switch to dtls/udp.
- **Matchmaking** (`MatchQueue`, `ConnectionManager.FindMatchAsync`) copies Space Cat Adventures' first-come queue, but uses
  Unity Lobby instead of its Cloudflare server. Find Match joins the longest-waiting match, or posts one and waits on
  the Connect screen as its host. A waiting host re-checks every 5 s and moves to an older match, so two players who
  start at the same moment still meet. Matches stay open until full (4), so new players can drop in mid-game.
- Only builds with the same `Application.version` and `MatchQueue.NetworkVersion` are matched. Bump `NetworkVersion`
  when a change stops older builds from playing with newer ones.
- **`DEV: Play Solo`** (Connect screen, only when `Debug.isDebugBuild`) goes straight to the first level alone. It uses NGO's
  `SinglePlayerTransport`, so it's offline, works in WebGL, and nobody can join. One dancing player is enough to clear a level there.
- All text uses `Assets/Art/Fonts/Grandstander-SemiBold.ttf` (the unused Lobby scene still has the old font). It's a fixed-weight file,
  because Unity ignores the weights in a variable font. Keep the license file next to it.
- Don't use `Task.Delay` (it never finishes in WebGL). Wait with `Awaitable.NextFrameAsync` instead.
- Player movement is **owner-authoritative** (`NetworkTransform.AuthorityMode = Owner`). It's simple, but not cheat-proof.
- **Hop timing** (`BallController`): the ball bounces for about 0.2 s on landing, so `groundedGraceTime` has to cover that or presses
  get lost. `hopBufferTime` keeps presses made just before landing.
- `CameraFollow.verticalFollow` is low (0.35) in Level 1, so hops lift the camera only slightly. A tall level needs it closer to 1.
- **Balling** (hold B, `BallDance`): the ball's sprite and colliders live on the Player prefab's `Body` child, and only that
  child dances, so the root keeps its velocity. A circle collider can't squash, so a capsule replaces it while dancing.
  Only the on/off state is synced; each copy animates it locally. Once a level is cleared (`GoalPlatform.IsLevelCleared`), every
  ball dances by itself and ignores input until the next level loads.
- `NetworkConfig.PlayerPrefab` is null on purpose. `PlayerSpawner` spawns balls only in level scenes.
- The Relay SDK is in `com.unity.services.multiplayer`. The standalone `com.unity.services.relay` is deprecated.
- Editor and dev builds sign in with a random auth profile so several local copies count as different players.
- NGO gotcha: `OnLoadEventCompleted` can fire before `Start()` in the new scene, so subscribe in `Awake()`.
- Keep `NetworkRigidbody2D.UseRigidBodyForMotion` **off**. In NGO 2.13.3 its 2D path breaks remote rotation
  (`InternalMoveRotation2D` uses `quaternion.z` as degrees).
- Browsers pause hidden tabs, so a web client can stall mid-scene-load. `LoadSceneTimeOut` is 15 s, and
  `PlayerSpawner` spawns stragglers on their late `OnLoadComplete`.
- Remote balls are kinematic locally (owner authority), so players can't push each other.
- For package APIs, read `Library/PackageCache/<pkg>@<hash>/` instead of guessing.

## Unity CLI (`unity`) — use this; the Editor is usually open, so batchmode is blocked

- `unity --json recompile --project-path .` after script changes. `unity command eval --code '...; return x;'` runs editor code.
- Check that new scripts really compiled (`recompile` can report success without including them, e.g. right after startup).
  If they're missing, delete and re-add the files with an `AssetDatabase.Refresh()` after each.
- The first `eval` after a reload often times out (5000ms) while Roslyn warms up, so retry. Long evals report that
  timeout but still finish, so verify the result afterward.
- `capture_game_view --save_path "Temp/x.png"` writes to `Assets/Temp/`. Move the file out and
  `AssetDatabase.DeleteAsset("Assets/Temp")`.
- Simulated keys (`InputSystem.QueueStateEvent`) only work after `editor_focus`. Release them with an empty `KeyboardState()`.
- Smoke test: `editor_play` → invoke the `Dev Solo` button to reach Level 1 alone, or `Find Match` for matchmaking. Alone, it keeps searching on the Connect screen as host, and
  `Cancel` stops it. A real match needs a second player. Delete the save a test writes in `AppData/LocalLow/DefaultCompany/we-ball/`.
- Two-player test without Multiplayer Play Mode: `unity command build --target StandaloneWindows64 --outputPath Builds/WinTest/we-ball.exe
  --options '["Development"]' --confirm true`, then launch it with `-join -logFile <path>` (dev builds only;
  `-join` presses Find Match once at startup).
  Building switches the active target, so switch back to WebGL afterward. It opens windows on the user's desktop,
  so ask first, or add `-batchmode -nographics` to run it without a window. Never screen-capture the desktop.
