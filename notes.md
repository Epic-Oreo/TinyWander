# TinyWander: plan

You *are* a little guy on the farm: walking around is the main way to play, not a mode you switch to.
In a loaded farm the avatar is always there, WASD walks it and the camera stays on it, and you work the farm
within reach of it (see "Interacting", "Watering" and "Chores" below). Works on its own, and with TinyMultiplayer installed too: then everyone sees each other's
little guys (see "Multiplayer" below). TinyWander never references TinyMultiplayer; the two meet only
through a small network bridge in TinyLib. Its own project in `TinyT.sln`, built like the others (TinyLib
reference, `TinyT.Shared.props`, auto-copy to `Mods/`). Local git repo, no commits yet.

**Status 2026-11-30:** steps 1–7 built, plus watering, chores (planting on step, item pickup) and TinyLib
controls. Clean build, stripped-API check clean. **Played once** (host + joiner on one machine): walking, the
camera and joining worked; that session found four problems, all fixed since but **the fixes are untested in
game**: no name tag over the host on a joiner, reach never enforced (`FieldRefAccess` type mismatch),
no way to water, placed seeds never planted. See "Next" at the end.

## What the game already gives us (checked in `TT_Decomp/`)

- **The little guy's look:** `LittleGuy` prefabs. `TinyUtility/GameActions.SpawnLittleGuys` already finds
  the person creator's `littleGuyPrefab` and spawns one next to an existing guy, so it starts on walkable
  ground. Reuse that lookup.
- **Animation:** `LittleGuy.anim` (Animator) with a `move` bool (`LittleGuy.AnimParams.Move`). Facing is
  `LittleGuy.Flipped`, which sets `localScale.x = -1` on `tTransform` and `antiFlipper` (so the name/emotion
  stay readable). Moving is `Rigidbody2D rb2D`; depth is a `SortingGroup` on the root.
- **Where you can walk:** the A* Pathfinding Project grid (`AstarPathfindingProject.dll`, now referenced).
  `AstarPath.active.data.gridGraph` is the same graph the guys path on, so walls, water and cliffs between
  terraces are already marked. `GetNearest(pos).node.Walkable` answers "can I stand here?".
- **Camera:** `Manager.cameraFollowOb` (Transform). When set, `Manager.CameraMovement` eases the camera to it,
  clamped to the farm, and fades the UI canvas (so **not used**: we move the camera ourselves). It's cleared by any click, Escape, or the
  `Horizontal`/`Vertical` axes, which are WASD/arrows. So WASD would both cancel the follow and pan the camera.

## How it works

1. **Always on:** as soon as a farm has loaded (`Manager.Started`, A* ready) the avatar spawns, and again
   after every farm load (also a TinyMultiplayer joiner's copy). `/wander off|on` and a TinyLib menu button
   turn it off for testing (this run only); off gives the camera back to the game.
2. **Take the starter guy** (decided 2026-11-30): you *are* the farm's starter (`GuyType.Starter` in
   `Manager.littleGuys`; a new save has only that one). It stays in `littleGuys` at its index, so it's
   saved with the farm (position, name, hat, level) and TinyMultiplayer syncs it to joiners as a worker.
   - No jobs: `CancelTask()` (drops what it carries, frees reservations), then `doingTask = true`,
     `doingCancellableTask = false`, and out of the private `joblessGuys`. The task assigner skips a guy
     that is doing a non-cancellable task. `doingTask` isn't saved and only `LittleGuy` itself writes it,
     so nothing in the save changes: its job toggles are left alone, and removing the mod gives a normal worker.
   - `LittleGuy` component disabled (no Update/FixedUpdate; kept for its Animator events), `Pathfinding`
     components disabled, tag `Guy` → `Untagged` so you can't pick yourself up.
   - `/wander off` (or a scene change) gives it back: components and tag restored, `doingTask = false`.
   - **Spawned copy instead** (never in `littleGuys`, destroyed on release): on a TinyMultiplayer joiner's copy
     (save slot 90; the host is the starter there, moved by the worker sync) and on a farm with no starter.
   - Only in a picked save slot (`CurrentSaveSlot != 999`): the main menu has a farm behind it.
3. **Move it (our own `Wanderer` MonoBehaviour on the avatar):** the TinyLib controls Walk Up/Down/Left/Right
   (WASD + arrows), 2.5 units/s, ×1.6 while Run (Shift) is held, in `Update` with `Time.unscaledDeltaTime`
   (the game's speed button changes `timeScale`). Step the axes separately: try X, then Y, each only if the
   target node is walkable, so you slide along walls. Sets `transform.position` (the `LittleGuy` that would
   use `rb2D` is disabled). Sets `move` on the Animator and flips `localScale.x` on the transforms `Flipped` uses.
4. **Camera:** a Harmony postfix on `Manager.CameraMovement` (runs in `Manager.LateUpdate`) eases the camera
   to the avatar and clamps it with the game's private `ClampCamera`, so zoom still works and the UI never
   fades. It stands aside while `ProgressUnlockManager.progressUnlockActive` or `waitCamMove` (the game's
   own unlock reveals). A Harmony prefix on `Manager.InputHelper.GetAxisRawRescaled` returns 0 for
   `Horizontal`/`Vertical`, so WASD doesn't also pan.
5. **Cleanup:** the avatar is destroyed on scene change (`OnSceneWasUnloaded`), so nothing leaks into the
   main menu; it respawns on the next farm.

## Multiplayer (when TinyMultiplayer is installed)

**Goal:** each player walks their own little guy; everyone sees everyone's, with the player's name and
colour. The walker is cosmetic: it changes nothing on the farm, so the host doesn't have to check it and
it doesn't touch the farm sync.

**The bridge (new, in TinyLib: `TinyLib/Api/ModNet.cs`).** Both mods already reference TinyLib, so it's the
meeting point and TinyWander still loads without TinyMultiplayer:

```csharp
public static class ModNet
{
  public static bool InSession { get; }                  // false when TinyMultiplayer isn't installed or not in a game
  public static byte LocalId { get; }
  public static IEnumerable<byte> Players { get; }        // ids of everyone else in the session
  public static string NameOf(byte id);
  public static Color ColorOf(byte id);                   // the same colours as the cursors
  public static void Send(string channel, byte[] data);   // to every other player, unreliable-ok, small
  public static void Listen(string channel, Action<byte, byte[]> onData); // from player id
  public static event Action<byte> PlayerLeft;
  public static event Action SessionEnded;
  // TinyMultiplayer fills these in (internal setters / a Provider interface); with nobody to fill
  // them, Send does nothing and InSession is false.
}
```

**TinyMultiplayer side** (also written into `multiplayer-plan.md`): one new message `ModData`
(client → host: string channel, bytes; host → all others: byte from id, string channel, bytes). The host
relays every channel without knowing what it is, so it works even if the host doesn't have TinyWander;
a game with no listener on a channel ignores it. Limits: channel ≤ 32 chars, data ≤ 1 KB, at most
30 messages/s per player (dropped above that). Protocol version bump. It wires `ModNet` to the
`Session` (local id, player list, names, `Presence.ColorOf`, leave and end events).

**TinyWander side (`WanderNet.cs`):**
- Channel `"TinyWander/pos"`. Payload 10 bytes: float x, float y (farm world position), byte flags
  (walking, moving, facing left), byte reserved. Send at 15 Hz while wandering, only when it changed,
  plus one "stopped" message (walking flag off) when you stop.
- On receive: one puppet per player id, made the same way as the local avatar but without the
  `Wanderer` input. Ease towards the last position the way `Presence.cs` eases cursors, set the `move`
  bool and facing from the flags, and draw the player's name above it in their colour.
- Puppets don't check walkability (the sender already did), so a joiner's copy that's slightly
  behind on buildings can't trap them.
- Remove a puppet on its "stopped" message, `PlayerLeft`, `SessionEnded` or a scene change.
- The host is the farm's starter guy, so joiners already see the host walk (worker sync); `WanderNet` is
  needed for the joiners' spawned guys. Joiners' copies keep the starter tagged `Guy`, so a joiner can
  still pick up the host's little guy (sent to the host as `DropGuy`); block that in TinyMultiplayer later.
- Joiners: the avatar works the same on a copy. Their copy's farm is the host's, so positions line up.

**As built (2026-11-30), differences from the above:**
- `ModNet` is `TinyLib/Api/ModNet.cs`, namespace `TinyLib` like the other Api files. `ModNet.IProvider`
  (`InSession`, `LocalId`, `OtherPlayers`, `NameOf`, `ColorOf`, `Send`), `Listen` (one listener per channel),
  `Deliver` (for the provider; a throwing listener is warned about once per channel), and `IsJoiner`
  (in a session and not the host), which replaced the save-slot-90 shortcut for "am I on a copy".
- No `PlayerLeft`/`SessionEnded` events: a puppet goes when its "gone" flag arrives, when its player isn't in
  `OtherPlayers`, after 3 s without a message (keep-alive every 1 s), or when the session/farm ends.
- Payload 9 bytes: float x, float y, byte flags (1 moving, 2 facing left, 4 gone).
- Name tags: puppets get one; on a joiner the host's starter guy gets one too (player 0), since it isn't a
  puppet (missing in the first playtest).
- The host (or anyone) whose avatar is the starter sends nothing: the worker sync already shows it. Only
  spawned avatars (joiners) send.
- The host relays `ModData` to every welcomed client, so a joiner gets puppets while its copy loads;
  `WanderNet` ignores messages until the farm is in.

**Things to check with two games:** the host's walk on the joiner (worker sync: is it smooth, does the walk
animation play there? probably not, `move` isn't synced); a joiner and the host both walking; the axis block on a joiner
(TinyMultiplayer doesn't patch `GetAxisRawRescaled`, so no clash); one player without TinyWander (they
see nothing, nothing breaks); leaving and rejoining mid-walk.

## Files

- `TinyWanderMod.cs`: takes the starter / spawns a copy, release, menu button, `/wander`, the controls, the
  camera and axis-block Harmony patches, `CheckGameAccess` (runs the reflection lookups at load).
- `Wanderer.cs`: the MonoBehaviour: input, walkable check, movement, animation, facing, watering animation.
- `Reach.cs`: limits the mouse's farm actions (and area planting) to within reach of the avatar.
- `Watering.cs`: T waters the hovered tile; joiners ask the host over ModNet.
- `Chores.cs`: planting a placed seed when you step on it; picking up dropped items (host, for every guy).
- `WanderNet.cs`: sends the local walker and shows the other players' (through `TinyLib.ModNet`), name tags.
- In TinyLib: `Api/ModNet.cs`. In TinyMultiplayer: the `ModData` message (`Net/`), `ModNetBridge.cs`.

## Steps

As built (steps 1–2): the avatar keeps its `LittleGuy` component but **disabled** right after spawn (before
its `Start`), instead of destroyed, so its Animator's events (`FootStepPlay`, ...) still have a receiver.
Its `Pathfinding` components are disabled too (their names are logged). Walking uses
`Time.unscaledDeltaTime` (the game's speed button changes `timeScale`) and sets `transform.position`.
A* here is 5.4+: use `NearestNodeConstraint`, and the project needs `PackageTools` and `Drawing` references.
Steps 3–4 as built: `move` bool set while the position changed; facing kept when walking straight
up/down; always on (the `G` toggle is gone), camera through our own postfix instead of `cameraFollowOb`.

1. ~~Spawn the avatar~~ (built). Check in game that it looks right and sorts behind and in front of trees.
2. ~~Movement and walkable check; camera; axis block~~ (built).
3. ~~Animation and facing~~ (built).
4. ~~Always on, menu button + `/wander`, cleanup on scene change~~ (built).
5. ~~Interacting: mouse limited to reach~~ (built, see below).
6. ~~`ModNet` in TinyLib, `ModData` in TinyMultiplayer, self-test case~~ (built; 127 checks pass).
7. ~~`WanderNet.cs`: send, puppets, names~~ (built). Joining tested once; puppets and tags still to check.
8. ~~Watering~~ (built after the first playtest; see "Watering").
9. ~~Chores: planting on step, item pickup~~ (built; see "Chores"). More chores: see "Next".
10. ~~Keys as TinyLib controls~~ (built; see "Controls").

## Interacting (step 5, as built: `Reach.cs`)

Decided 2026-11-30: you keep using the mouse, but it only reaches the farm within `Reach.Tiles` (2) tiles of
the tile the avatar stands on, a 5×5 square, so you walk up to things to work on them. (First built as a
2.5-unit circle; changed to a square after the first playtest, see area planting below.)
- **Area planting/marking** (drag a rectangle, then confirm: `AP_ConfirmPlant`, `AP_MarkPlantsForHarvest`,
  `AreaPlantHandling`) uses every tile between `ap_startPos` and `ap_endPos`, not the hovered tile, so the first
  version let you plant far out of reach (walk while dragging, or confirm later). Both corners are now clamped
  into the reach square every frame while a rectangle is being dragged or waits for confirm, and again in
  prefixes on the two confirms (`Priority.First`, before TinyMultiplayer's prefix sends the rectangle to the
  host). The marked area is redrawn with the game's `AP_SetMarkedArea`. Check: does a right-drag (marking)
  rectangle still look right after it's redrawn (that method checks the right mouse button)?
- Every farm action (plant, harvest, grab, buildings, fishing, land, destruction) reads `Manager.mousePos`.
  A postfix on `Manager.Update_MouseSetterPart1` moves it to the game's own `outsideTheMapBase`
  (-999, -999) when the hovered tile is out of reach: nothing is hovered, the highlighter fades, clicks
  hit nothing. Menus use screen positions (`mouse_SCRPos`), so they still work anywhere.
- The game draws its cursor at `mousePos`; a postfix on `CursorHandler.Update` puts it back on the real
  mouse. Coming back into reach snaps `currentHighlightPos` so the highlighter doesn't fly in from -999.
- Exempt: the auto seeder's area editor (`autoSeederEditActive`), which picks tiles across the farm.
- Actions in reach run the game's normal code, so TinyMultiplayer's action hooks see them unchanged.
- **Multiplayer to fix later:** TinyMultiplayer's `Presence` sends `Manager.mousePos`, so out of reach other
  players see your cursor at -999 (off screen). Fine for now; `WanderNet` shows the little guy instead.
- Check in game: big buildings (clicking a far tile of a building whose near edge is in reach is refused),
  dragging a seed across tiles that leave reach, the fishing spot on the river, build mode placement.
- Later maybe: show the reach (a faint circle), or a keyboard key to act on the tile in front of you.

**Bug found 2026-11-30 (second playtest):** `Reach` declared `currentHighlightPos` as `Vector3`, but it's a
public `Vector2`. Harmony's `FieldRefAccess` throws for a value-type mismatch, so `Reach`'s static initializer
failed on every access: reach was never enforced (the first "planting out of reach" report) and watering,
which reads `Reach.OutOfReach`, threw every frame. Fixed (plain field access), and `TinyWanderMod.CheckGameAccess`
now runs the static initializers of `Reach`, `Wanderer` and `TinyWanderMod` at load, so a mismatch is one clear
error in the log. Rule: check field types in `TT_Decomp/` before `FieldRefAccess`; use public fields directly.

## Watering (`Watering.cs`, added 2026-11-30 after the first playtest)

The base game has **no player watering**: only workers (`TasksToAccomplish.Water` → `Manager.WaterTile`),
rain and sprinklers water. You don't take jobs, so a new save (you're the only guy) never got watered.
- **T** (hold on a tile 0.5 s, a bar fills over your head; or hold and sweep the mouse) waters the hovered tile if in reach and `WaterTile` would accept
  it (dirt, not water, not `farm_Empty`). Plays the workers' `watering` animation and `wateringSounds`.
- shortcut: the can never runs dry (workers refill at the shore every 30 uses).
- Joiner: sends `TinyWander/water` (int x, int y) over ModNet; the host checks it's within `Reach.Tiles + 1`
  of that player's puppet and calls `WaterTile`; the farm sync shows it. Pos flag 8 = watering, so puppets
  play the animation too.
- The taken starter gets `doingTask = true` re-asserted every frame, in case an animation event or game call
  finishes a "task" on it.
- Other worker-only jobs: see "Chores" below.

## Chores (`Chores.cs`, added 2026-11-30)

The worker tasks (`Manager.taskDelegates`): Supply, Interact, HarvestMark, Carry, Water, Plant, Harvest, Weed,
Pluck. What the player could *not* do by hand, and what TinyWander does about it (host/single player only; a
joiner's copy shows the host's farm):
- **Plant:** placing a seed (click `PlacePlantOrBuilding`, area `DelayedSeedCreate`, a joiner's action in
  TinyMultiplayer's `ActionSync`) only calls `CreateSeedObject`; the tile isn't `isPlanted` and doesn't grow
  until a worker's Plant task calls `PlantSeed`. **Decided 2026-11-30:** you do that job by walking: a placed
  seed (`HasUnplantedSeedCheck`, not `currentlyTargeted`) is planted when a little guy (yours, or a joiner's
  puppet on the host) steps onto its tile. Not on placement (tried first; the user wants to walk to each seed).
- **Carry:** harvests drop items (`SpawnItemWithBounce` → `BounceItem`, which tags them `Carry` and adds a
  `CarryItem` to `itemsToCarry` when they land); workers carry them to storage (`AddMaterials` →
  `Manager.AddItems`, then `ItemTracker.ReleaseItem` returns the object to the pool). The player can't
  click them. Now: walk within 0.7 units to pick them up the same way (`RemoveCarryItem`, `AddItems`,
  release), with the pickup sound. The host also collects for each joiner's puppet position, into the shared
  inventory, so joiners need no new message.
- **Still worker-only:** HarvestMark (area "mark for harvest": you can still click-harvest each plant),
  Supply (carrying ingredients to production buildings), Interact (collecting from buildings), Weed, Pluck,
  worker fishing. Check in game which of these matter.

## Controls (2026-11-30)
Walk (W/A/S/D + arrows), Run (Left/Right Shift) and Water (E) are TinyLib controls (`TinyWanderMod.WalkUp`...),
rebindable in Settings → Controls or `UserData/TinyLib/Controls.cfg`. Walking no longer reads the game's
`Horizontal`/`Vertical` axes, so a controller stick doesn't walk any more (it never was a goal; add if wanted).

## Open questions (answer by trying in game)

- Does the prefab's Animator idle cleanly without `LittleGuy` driving it (it uses `idleType`, `sitting`, ...)?
- ~~Which A* movement component is on the prefab?~~ Answered in the 2026-11-30 playtest: only a `Seeker`
  (log: "Switched off on the avatar: Seeker"); `LittleGuy` itself does the path following.
- Do terrace heights change sorting or the shadow (`shadowObject`) offset when walking up a level?
- ~~Which tag is safe instead of `Guy`?~~ `Untagged` (the game's own `Manager.tag_Untagged`); nothing in the
  click handling looks for it. Check in game that you can't pick yourself up.

## Later, if the test works

- Hide your own mouse cursor from other players while you're walking (the little guy shows where you are).

## Next (as of 2026-11-30)

**Test in game first** (none of this has run yet): reach (5×5, area planting clamped), T watering (host and
joiner), planting a seed by stepping on it, walking over dropped items to pick them up, name tags (host on a
joiner, joiners on the host), the controls (Settings → Controls, `Controls.cfg`, `/controls`).

Then:
1. **Remaining worker-only jobs** (see "Chores"): supplying production buildings, area "mark for harvest",
   collecting from buildings (Interact), weeding, plucking. Same rule: you walk to each one.
2. **Multiplayer gaps:** a joiner can pick up the host's little guy (the copy's starter keeps tag `Guy`;
   block `DropGuy`/grab for it in TinyMultiplayer); out of reach, TinyMultiplayer's `Presence` sends your
   cursor at -999 (off screen); the host's walk on joiners comes from the worker sync, which probably
   doesn't carry the walk animation.
3. **Decisions for the user:** should the watering can need refilling (workers refill every 30 uses)? Is
   2 tiles of reach right? Controller support (walking no longer reads the game's axes)?
4. The other open questions above (Animator idle without `LittleGuy`, terrace heights and sorting).


## Space: plant / harvest (2026-11-30)
- Hold **Space** (`TinyWanderMod.Plant`) on a placed seed (0.5 s) or a ripe plant (1 s, the sickle's hold time) until the bar over your head fills. Target: the tile you stand on, else the hovered tile in reach (trees block walking). Ripe = what the sickle harvests without cutting down (`producer ? isProducable : isHarvestable`); unripe plants are never touched. Harvest shakes the plant with `HitPlant` each frame, like the sickle.
- `HoldTimer` (in `Chores.cs`) is shared with T watering (0.5 s per tile). Unscaled time, like walking.
- Joiners time it locally, then send the cell on `TinyWander/chore` (watering: `TinyWander/water`); the host checks `Reach.InReachOf` and does it with `PlantSeed`/`HarvestPlant`/`WaterTile`.
- Untested in game.
