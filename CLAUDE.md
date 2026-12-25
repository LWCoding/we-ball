# We Ball

2D co-op platformer where every player is a ball. Uses Netcode for GameObjects over Unity Relay, with a
find-a-match queue on Unity Lobby (no join codes).
Unity 6000.3.24f1, URP 2D, new Input System only. Flow: Connect (Find Match) → Lobby (host picks save slot) → Game.

## Non-obvious decisions

- **Never generate GameObjects from code** (no generator scripts, no runtime-built UI or levels). Put objects directly
  in scenes. **Prefabs only for things spawned at runtime** (currently just `Assets/Prefabs/Player.prefab`), not for
  one-off scene objects like cameras, menus, or level blocks.
  For editor edits via the CLI, use `run_script` (a static class in a .cs file). `eval` doesn't support `using` directives.
- `Lobby Menu` (Lobby scene) is an in-scene NetworkObject. After changing it, re-save the Lobby scene so its `GlobalObjectIdHash` stays valid.
- **Relay uses `wss` + `UseWebSockets` on all platforms**, so WebGL (itch.io) works and web and desktop players can mix. Don't switch to dtls/udp.
- **Matchmaking** (`MatchQueue`, `ConnectionManager.FindMatchAsync`) copies Space Cat Adventures' first-come queue, but uses
  Unity Lobby instead of its Cloudflare server. Find Match joins the longest-waiting match, or posts one and waits on
  the Connect screen as its host. A waiting host re-checks every 5 s and moves to an older match, so two players who
  start at the same moment still meet. Matches stay open until full (4), so new players can drop in mid-game.
- Only builds with the same `Application.version` and `MatchQueue.NetworkVersion` are matched. Bump `NetworkVersion`
  when a change stops older builds from playing with newer ones.
- **`DEV: Play Solo`** (Connect screen, only when `Debug.isDebugBuild`) goes straight to Game alone. It uses NGO's
  `SinglePlayerTransport`, so it's offline, works in WebGL, and nobody can join. No lobby and no save (`GameSession.CurrentSave` is null).
- Don't use `Task.Delay` (it never finishes in WebGL). Wait with `Awaitable.NextFrameAsync` instead.
- Player movement is **owner-authoritative** (`NetworkTransform.AuthorityMode = Owner`). It's simple, but not cheat-proof.
- **Balling** (hold B, `BallDance`): the ball's sprite and colliders live on the Player prefab's `Body` child, and only that
  child dances, so the root keeps its velocity. A circle collider can't squash, so a capsule replaces it while dancing.
  Only the on/off state is synced; each copy animates it locally.
- `NetworkConfig.PlayerPrefab` is null on purpose. `PlayerSpawner` spawns balls only in the Game scene.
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
- The first `eval` after a reload often times out (5000ms) while Roslyn warms up, so retry. Long evals report that
  timeout but still finish, so verify the result afterward.
- `capture_game_view --save_path "Temp/x.png"` writes to `Assets/Temp/`. Move the file out and
  `AssetDatabase.DeleteAsset("Assets/Temp")`.
- Simulated keys (`InputSystem.QueueStateEvent`) only work after `editor_focus`. Release them with an empty `KeyboardState()`.
- Smoke test: `editor_play` → invoke the `Dev Solo` button to reach Game alone, or `Find Match` for matchmaking. Alone, it keeps searching on the Connect screen as host, and
  `Cancel` stops it. Lobby needs a second player. Delete the save a test writes in `AppData/LocalLow/DefaultCompany/we-ball/`.
- Two-player test without Multiplayer Play Mode: `unity command build --target StandaloneWindows64 --outputPath Builds/WinTest/we-ball.exe
  --options '["Development"]' --confirm true`, then launch it with `-join -logFile <path>` (dev builds only;
  `-join` presses Find Match once at startup).
  Building switches the active target, so switch back to WebGL afterward. It opens windows on the user's desktop,
  so ask first, or add `-batchmode -nographics` to run it without a window. Never screen-capture the desktop.
