# AutoQueueBuild — Design

## Goal

In Dyson Sphere Program, clicking a building in the **bottom build bar** when you own **zero**
of it does nothing but flash *"insufficient materials."* This mod: if the building's full
craft tree is affordable from current inventory, queue it into the mecha **replicator**
instead.

## Player-facing decisions (agreed)

| Decision | Choice |
|---|---|
| Craft depth | **Recursive / full chain** — queue missing intermediates too |
| Quantity per click | **One** |
| Trigger | **Bottom build bar** click (the always-visible build bar, *not* a separate quickbar — DSP has none) |

## Key finding: the game already does the hard part

Decompiling `Assembly-CSharp.dll` (this install: game build under
`D:\Programs\Gaming\Steam\steamapps\common\Dyson Sphere Program`) shows `MechaForge` already
implements exactly the requested behaviour:

- **`MechaForge.AddTask(int recipeId, int count)`**
  1. Rejects locked recipes (`gameHistory.RecipeUnlocked`).
  2. Calls **`TryAddTask`** — a *non-destructive* feasibility test. It copies the player's
     package into a scratch `StorageComponent` + `ItemBundle` and walks the whole craft tree.
     Returns `false` if the tree isn't fully affordable from current inventory.
  3. Only on success calls **`AddTaskIterate`**, which **recursively** creates child
     `ForgeTask`s for every missing ingredient using `ItemProto.handcraft`, wiring children to
     parents via `parentTaskIndex` so intermediates feed their parent. Depth-capped at 20.
  4. Returns the created `ForgeTask`, or `null` if anything made it infeasible.

Consequence: **no custom recipe graph, no recursive planner, no material math in the mod.**
The engine owns feasibility, recursion, ingredient reservation, and refund-on-cancel
(`CancelTask` returns served items to the package). The originally-planned `CraftPlanner` /
`RecipeGraph` are deleted.

### Verified game API (all present in this build)

| Symbol | Notes |
|---|---|
| `Mecha.forge` | public field, `MechaForge` |
| `MechaForge.AddTask(int, int)` | returns `ForgeTask` / `null` |
| `ItemProto.handcraft` | `RecipeProto` used when handcrafting this item |
| `ItemProto.handcraftProductCount` | output per craft |
| `StorageComponent.GetItemCount(int)` | inventory count |
| `Player.package` / `Player.mecha` / `Player.inhandItemId` | |
| `GameMain.mainPlayer` / `GameMain.history` / `GameMain.gameTime` | |
| `GameHistoryData.ItemUnlocked(int)` / `RecipeUnlocked(int)` | |
| `UIRealtimeTip.Popup(string, bool, int)` | on-screen tip |
| `VFAudio.Create(string, Transform, Vector3, bool, int, int, long)` | click sound |

## The hook

`UIBuildMenu.OnChildButtonClick(int index)` is the bottom build bar's click handler. Verified:

- Mouse clicks on a building **and** the number-key build shortcuts both route through it
  (the keyboard path calls `OnChildButtonClick(k)` inside `UIBuildMenu.Update`).
- DSP has no separate customizable quickbar — searching the assembly, the only `*Shortcut*`
  symbols are Steamworks API; the second `OnChildButtonClick` is `UISandboxMenu` (sandbox
  veins), irrelevant.

The exact vanilla branch we replace, for an item you own 0 of:

```csharp
int iD = protos[currentCategory, index].ID;
...
if (player.package.GetItemCount(iD) <= 0 && (currentCategory != 9 || index != 1))
{
    if (!flag)   // flag == this was a double-click (opens replicator instead)
    {
        GameMain.data.warningSystem.Broadcast(EBroadcastVocal.InsufficientMaterials);
        UIRealtimeTip.Popup("Insufficient materials".Translate(), sound: true, 2);
    }
    return;      // refuses to select the building
}
```

## Patch strategy

A single **Harmony `Prefix`** on `OnChildButtonClick` (`Patches/BuildMenuClickPatch.cs`).
Return `true` = run vanilla unchanged; return `false` = we handled it (vanilla skipped).

1. `Enabled` off → `true`.
2. Resolve `proto = protos[currentCategory, index]` exactly as vanilla (guard bounds/nulls).
   `protos` is a **private static** `ItemProto[16,13]` — read via reflection
   (`AccessTools.Field`). `currentCategory` is public. Player is taken from
   `GameMain.mainPlayer` (menu's private `player` == mainPlayer).
3. Respect the same unlock gate (`showButtonsAnyways || history.ItemUnlocked`).
4. If `GetItemCount(iD) > 0` → `true` (vanilla selects into hand).
5. Foundation special case (`cat == 9 && index == 1`) → `true`.
6. Double-click (private `dblClickIndex`/`dblClickTime` via `FieldRef`, 0.33s window) → `true`
   so the stock "double-click opens replicator" survives.
7. `recipe = proto.handcraft`; null or locked → `true` (vanilla gives correct "insufficient").
8. `task = mecha.forge.AddTask(recipe.ID, CraftsPerClick)`:
   - `null` → `true` (not enough raw materials; vanilla feedback is correct).
   - non-null → success: refresh `dblClickIndex/Time` (so a fast second click still opens the
     replicator), optional tip + sound, return **`false`** (suppresses the vanilla
     "insufficient materials" spam we just superseded).

Why prefix-return-false rather than a transpiler: the target branch simply refuses and
returns, so skipping it loses nothing except the "insufficient" broadcast we *want* gone in
the handled case. No fragile IL editing; only well-defined public/reflected members.

## Config

`BepInEx/config/com.livinginstinkt.dsp.autoqueuebuild.cfg`

- `General.Enabled` (bool, true)
- `General.CraftsPerClick` (int, 1, range 1–100)
- `Feedback.ShowTip` (bool, true)
- `Feedback.PlaySound` (bool, true)

## Edge cases

- **Locked / non-handcraftable** (e.g. plasma-refined items): `handcraft == null` or locked →
  defer to vanilla. Correct.
- **Recursion / cycles**: owned by `AddTaskIterate`'s depth cap (20). Not our concern.
- **Eager reservation**: `AddTaskIterate` takes ingredients from the package immediately
  (`package.TakeItem`) and models child→parent feeding, so a multi-level queue placed in one
  shot is internally consistent — the earlier "eager vs lazy" risk is resolved: it's eager but
  self-consistent, and `TryAddTask` guarantees feasibility before any of it happens.
- **Double / rapid clicks**: handled (step 6 + timer refresh). First click queues; a fast
  second click opens the replicator, as in vanilla.
- **Not in game / null player**: guarded; menu only exists in-game anyway.

## Build & deploy

SDK-style `net472` project (`AutoQueueBuild.csproj`). References the game's
`Assembly-CSharp.dll` + `UnityEngine.CoreModule.dll` and BepInEx `BepInEx.dll` + `0Harmony.dll`
from the r2modman **Singleplayer** profile
(`...\r2modmanPlus-local\DysonSphereProgram\profiles\Singleplayer\BepInEx\core`), with
`Microsoft.NETFramework.ReferenceAssemblies` so it builds under the .NET SDK without VS.

`dotnet build -c Release` → an `AfterBuild` target copies the DLL into that profile's
`BepInEx\plugins\LivingInstinkt-AutoQueueBuild\`. Paths are properties at the top of the csproj.

## Manual test plan

1. New/creative save, tech that unlocks the target building present.
2. Empty inventory of the building; hold enough raw mats for the whole tree → click it in the
   build bar → tasks appear in the replicator (intermediates before the building); vanilla
   never shows "insufficient".
3. Remove a raw material so the tree is unaffordable → click → nothing queued, vanilla
   "insufficient materials" plays.
4. Own ≥1 of the building → click → selects into hand as normal (mod inert).
5. Double-click a zero-inventory building → replicator opens focused on it.
6. Toggle `Enabled=false` → fully vanilla.

## Compatibility

- **Nebula (multiplayer)**: forge tasks are local mecha state; expected fine but untested —
  flagged for a pass with Nebula loaded.
- **DSPReplicatorPlus / More_Replication**: they alter replicator *throughput/UI*, not the
  build-bar click path we hook — no expected conflict.

## Feature 2 — auto-craft while placing (mid-build empty)

Selecting a building you own keeps it in hand; placing consumes inventory, and when it hits 0
the game marks each pending `BuildPreview.condition = EBuildCondition.NotEnoughItem` (set in
`BuildTool*.CheckBuildConditions`, `count2 == 0` branch) and construction stalls.

**Hook:** postfix `PlayerAction_Build.GameTick(long timei)`. Cheap gates first
(`Enabled`/`PlacementCraft`, `timei % CheckIntervalTicks`, `inhandItemId > 0`,
`package.GetItemCount(hand) == 0`), then scan `activeTool.buildPreviews` (`activeTool` is a
public property; falls back to `noneTool`) for a `NotEnoughItem` preview whose `item.ID`
matches the hand item. If found and the item is handcraftable/unlocked, keep the replicator
topped up to `PlacementBuffer` crafts:

```
want = PlacementBuffer - QueuedCrafts(forge, recipe.ID)          // ForgeInfo
affordable = min(want, forge.PredictTaskCount(recipe.ID, want))  // game's own feasibility
if (affordable > 0) forge.AddTask(recipe.ID, affordable)
```

Self-limiting: once queued == buffer nothing more is added; as crafts complete and are consumed
by construction, the buffer refills. Only fires while you own **0** of the hand item (the
"placing on empty" case), matching the request.

## Feature 3 — build-bar icon overlay (queued qty + ETA)

**Hook:** postfix `UIBuildMenu._OnUpdate()` — the per-frame refresh that already rewrites
`childNumTexts[l]` (inventory count) for the 12 child buttons of categories 1–9.

- One small `Text` per button slot is created once (`EnsureOverlays`), as a **fresh**
  `GameObject` (not a clone of `childNumTexts` — avoids inherited components rewriting it),
  font copied from `childNumTexts[l]`, anchored top-centre of the button.
- Each throttled update (every ~6 game ticks) computes, for `protos[currentCategory, l]`:
  `QueuedCrafts` (sum of top-level `ForgeTask.count` with `recipeId == handcraft.ID`) and
  `SecondsUntilDone` (cumulative remaining ticks of `tasks[0..lastForRecipe]`, mirroring
  `MechaForge.GameTick`'s `totalTime` maths). Text is `"+N\n12s"`, blank when nothing queued.

`ForgeInfo` (Core) holds the read-only forge queries shared by Features 2 and 3.

**Known tuning point:** overlay position/size were set from the decompiled `RectTransform`
without in-game iteration — the top-centre anchor + `anchoredPosition (0, 4)` may need nudging.
Config `UI.ShowBarOverlay` toggles it.

## Out of scope (possible later)

- "Craft a full stack" mode (`AddTask` already takes a count; `PredictTaskCount` gives the max
  affordable).
- Modifier-key gate (e.g. only auto-queue while holding a key).
- Alt-recipe selection when an item has multiple handcraft recipes (`ItemProto.handcrafts`).
