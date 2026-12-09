![PoV Tree Trim](https://cdn.hexium.gg/upload/3571/images/0c9a9fc9594a24b3aadce05c.png)

# PoV Tree Trim

> **Unofficial sub mod** by Valheim_Senfdeckel. It is not part of Path of Valheiman and is not made, supported or endorsed by treextr or by the authors of the other mods it works with.

> **For Path of Valheiman 7 (7.5.1).** PoV 7 is not on Hexium yet, so this package lists no PoV dependency: install **Path of Valheiman 7** yourself. Without Path of Valheiman the plugin switches itself off. This package replaces **PoV Tree Trim PoV 7 temporary**, which is no longer listed. It is the same plugin: remove the old package before you install this one, and never install both. Settings carry over (same plugin ID and config file).

Small client fix for **Path of Valheiman 7**: the passive tree window no longer freezes while the mouse moves over nodes. Tooltips and the weapon damage preview show the same text as before. They are only computed later and in smaller steps.

## The problem

In PoV 7 the game can freeze for about a second each time the mouse passes over a node in the passive tree window, also while you drag or zoom the tree. It does not happen while the mouse stands still.

Read from PoV's code and measured in the game:

- PoV builds the complete tooltip at once for every node the mouse touches, without a waiting time.
- Each tooltip runs full stat computations of the character: one for the text and, with PoV's setting `Damage panel by the tooltip` on, two more plus two per weapon in the hotbar. All of them run in the same frame.
- Inside a stat computation PoV recomputes three values of the class tree for every allocated node (`JotunHeir.SmallNodeBoost`, `NornOracle.SaturationShare`, `NornOracle.SaturationRadius`). Each call reads the class nodes of the player again through `ClassTrees.AddStats`. PoV keeps the result for one frame only. From PoV 7.3.0 on it keeps the first of the three per frame itself; the other two are still recomputed.

Measured under PoV 7.3.0 on one PC with one character (303 allocated nodes, 13 socketed jewels, 2 weapons in the hotbar, class `JotunHeir` in PoV's code), by a scripted test client in a local world:

| | Without the plugin | With the plugin |
|---|---|---|
| Passing over a node | 1032 ms on average, longest 1427 ms (20 nodes) | 0.06 ms on average (100 nodes) |
| Resting on a node, compute time | 1043 ms in one frame | 60 ms, spread over about 5 stat computations |

Under PoV 7.2.1, with the same character, the step timing showed where the time goes: about 730 calls of the three class values per stat computation, together about 930 ms, while PoV's `Progress.FinishStats` itself took 5 ms. Read from the code, the number of calls grows with the number of allocated nodes. Other characters, other classes, a character without a class and a slower PC were not measured.

Without this plugin, switching off PoV's `Damage panel by the tooltip` (section `5. Controls`) removes the preview and its share of the cost. One stat computation per node passed over remains.

## What it does

- **Hover delay.** A tooltip that the mouse triggers by moving onto a tree node opens only when the mouse has rested on that node for 0.12 s. Passing over nodes, dragging and zooming build no tooltip at all.
- **Damage preview later and in steps.** The weapon damage preview beside the tooltip ("Node effects on weapons") starts 0.25 s after the tooltip and is computed over several frames, with a budget of 6 ms per frame (at least one stat computation per frame). PoV's own `FillDmgPanel` runs several times for this. The preview stays hidden until a pass in which every number is really computed.
- **Reuse within a tooltip.** The same stat computation is done once per tooltip. The tooltip text and the "after" half of the preview are the same computation.
- **Reuse of current values.** The "before" half of the preview (your current values, per weapon) is kept while you look at several nodes. It is dropped when PoV reports a change (`Progress.AfterChange`), when the allocated, pending or refund selection, the active class, its chosen nodes, the equipment or the inventory change, and after 3 seconds at the latest.
- **Class values once per stat computation.** The three class values named above are computed once per stat computation and reused until that computation ends. Nothing is kept beyond it.
- **Guard for the spreading.** If a spread stat computation takes longer than 100 ms, that pass is finished within the same frame. After three such previews in a row the spreading stays off for the session, with one log line.
- **Stopwatch.** One line in the BepInEx log every 30 seconds of tree use and when the tree is closed: tooltips, stat computations, their times and what was saved. A single tooltip of 150 ms or more gets its own line, at most one every 10 seconds. `Deep timing` also times every step of PoV's stat computation. The log lines are in German.

In the measured run the tooltip stood after 0.18 s, and tooltip plus damage preview were complete after 0.81 s on average (longest 0.98 s), counted from the moment the pointer came onto the node.

What it does not change:

- No stat, no number and no game rule. The text of tooltip and damage preview is PoV's own; in the automated run it was compared character by character with the plugin switched off (see Status).
- PoV itself is not modified. The plugin reaches it by reflection and Harmony patches at runtime.
- Tooltips that do not come from the mouse moving onto a tree node get no delay. In the automated run a class node and a craft tree node showed at once, and pinned tooltips (Alt, click-hold) and the search behaved as without the plugin.
- With PoV's `Damage panel by the tooltip` off, no preview is computed, as in PoV.
- Nothing is sent over the network and nothing is stored on the character or in the world.

## Installation

Install with a mod manager (for example Gale), or put the DLL into `BepInEx/plugins/Valheim_Senfdeckel-PoV_Tree_Trim/`.

**Client only.** Not needed on the server; on a dedicated server the plugin switches itself off with a log line. There is no version check between players: someone without the plugin can still join and simply still has the problem.

## Configuration

`BepInEx/config/senfdeckel.povtreetrim.cfg`. All settings take effect at once, without a restart.

| Section | Setting | Default | Meaning |
|---|---|---|---|
| General | Enabled | true | Master switch. Off gives PoV's unchanged tree window back |
| Tooltip | Hover delay | 0.12 | Seconds the mouse has to rest on a tree node before its tooltip opens (0 to 1). 0 opens tooltips at once, as PoV does |
| Damage preview | Preview delay | 0.25 | Seconds after the tooltip before the weapon damage preview starts to compute (0 to 2). 0 starts on the next frame |
| Damage preview | Spread over frames | true | Compute the damage preview over several frames instead of in one long frame. It appears when every number is ready |
| Damage preview | Frame budget ms | 6 | Milliseconds per frame the spread preview may use (1 to 50). At least one stat computation runs per frame |
| Damage preview | Reuse current values | true | Keep the "before" half of the preview while you look at several nodes, until the tree, jewels or equipment change |
| Damage preview | Spread limit ms | 100 | If a spread stat computation takes longer than this, the preview finishes within the same frame; after three such previews in a row spreading stays off for the session (0 to 1000). 0 never falls back |
| Stat computation | Reuse class values | true | Compute the three class values once per stat computation instead of once per allocated node |
| Diagnostics | Stopwatch | true | One log line every 30 seconds of tree use |
| Diagnostics | Slow tooltip ms | 150 | A single tooltip that takes at least this long gets its own log line, at most one every 10 seconds (20 to 5000) |
| Diagnostics | Deep timing | false | Also time every step of PoV's stat computation and add the shares to the stopwatch line. Costs a little time itself |

## Compatibility

- Made for Path of Valheiman 7.2.1 and 7.3.0; in offline binding tests the same DLL also binds with everything on to 7.4.0, 7.5.0 and 7.5.1; in the game it also runs with 7.5.1 (see below). The plugin does not reference PoV.
- Before it patches anything, the plugin checks the places in PoV it relies on. For the parts that reuse results it also compares a fingerprint of PoV's method bodies (opcodes and the names of the methods, fields, types and strings they use, including the bodies of their lambdas and iterators; numbers the compiler assigns and numeric constants are not part of it).
- It stays off completely and writes a log line if
  - Path of Valheiman is not loaded, or the game runs as a dedicated server;
  - `TreeWindow.ShowTooltip(Node)`, `FillDmgPanel(Node)`, `PlaceDmgPanel()`, `TreeWindow.IsOpen`, `NodeView.OnPointerEnter`, or the fields `tipNode`, `hoveredOption`, `dmgPanel` or `NodeView.hover` are missing or have another signature;
  - `NodeView.OnPointerEnter` no longer calls `ShowTooltip`, or `ShowTooltip` no longer calls `FillDmgPanel`;
  - Harmony cannot apply the patches.
- The spreading and the reuse of stat computations stay off, while the hover delay and the preview delay keep working, if `TreeWindow.StatsShown`, `AsIfWorn`, `Preview.Build`, `Progress.AfterChange` or one of the fields read for them is missing, if these methods no longer call each other as checked, if `Preview` does more than read a set of stats, or if the body of `FillDmgPanel`, `StatsShown`, `AsIfWorn` or `Preview.Build` is not the one the plugin was checked with.
- The reuse of a class value stays off if the body of its function, of `NornOracle.Rows`, of `ClassTrees.AddStats` (in 7.3.0 together with `ClassTrees.CountedNodes`) or of `StatsShown` is not the checked one. The numbers are still right then, but the main cost is back.
- After a PoV update the plugin can therefore be partly or completely off until it is updated. The startup line in the log (German) says which parts are on: `ueber mehrere Bilder verteilt und mit Speicher` and `3 von 3 Stellen` mean everything is on.
- While the game runs: if a delayed tooltip cannot be shown, or a spread preview pass fails, the plugin writes one warning and that part stays off for the session. PoV then computes it itself as before.

PoV versions:

- **7.5.1:** in our players' setup since 2026-12-09 (our Version 3.0.0); version 1.0.3 is the same code as 1.0.2. In an offline binding test against the 7.5.1 DLL everything is on and the patches are accepted (core logic 90 checks, fingerprint 22 checks, 0 failed). In a free test by one player (about 17 minutes; the client loaded 101 plugins, 0 failed) the startup line reported everything on (`3 von 3 Stellen`) and the plugin wrote no error line. No measurement was taken there. The startup line still names 7.2.1 and 7.3.0.
- **7.5.0:** not run in the game. Offline binding test: everything on, patches accepted. Read from PoV's code, PoV 7.5.0 added a cache to `NornOracle.BoostOf`, which removes part of the cause; the stat computations for every node passed over remain. Whether the plugin is still needed under 7.5 was not measured: the planned run with and without it did not take place.
- **7.3.0:** checked in the game with the automated run below. Everything on.
- **7.2.1:** version 1.0.2 was checked only offline against the 7.2.1 DLL (everything on). In the game, 7.2.1 was run with 1.0.1, which has the same core logic.
- **7.4.0:** not run in the game. In an offline binding test against the 7.4.0 DLL all stored fingerprints matched and all 8 patches were accepted. The startup line still names 7.2.1 and 7.3.0.
- **7.0.2:** not run in the game. The offline binding test reports only the hover delay and the preview delay there, because `Preview.Build` differs.
- PoV 6 and other PoV 7 versions: not checked.

Other mods:

- Loaded together with it in the automated run: Beyond 0.134.20, SeneaL PoV Bridge 4.9.0, PoV Pockets 1.1.0, Path of Valheiman Performance Boosts 2.3.5, PoV Cluster Jewels 2.2.0 and PoV Unique Jewels 1.0.3. The run found no error line of any mod in its cases.
- Beyond also patches `NodeView.OnPointerEnter`. The plugin's patch there returns nothing, so it runs either way. Beyond's Atlas tab in the tree window was not checked.
- Jewels: taking a jewel out of a socket and putting it back was checked; tooltip and preview follow. Cluster jewels were not taken out in the run, and unique jewels in sockets were not checked.
- kts PoV_Tree_Helper: not checked together with this plugin.
- If PoV changes the tooltip computation itself, this plugin is no longer needed.

## Status

- **Checked in the game with an automated run, not by hand.** On 2026-12-07 a scripted test client ran version 1.0.2 under PoV 7.3.0 in a local world, without a server, with a copy of a real character: 90 checks passed, 0 failed, 1 case left out (the tree window there had no Atlas tab from Beyond).
- The run covers: the startup line, passing over 100 nodes (40 of them while dragging and zooming), resting on 8 nodes, allocating a node, mastery options, a jewel out and in, swapping a weapon in the hotbar, pinned tooltips, the search, a class node, the craft tree, `Enabled` off and on while the game runs, and `Deep timing`. Where a tooltip or preview is shown, its text was compared with the same step done with the plugin switched off.
- The plugin's own counters over that run: 166 stat computations done and 446 answered from reuse (73 % of the 612 requested), 101 of 132 delayed tooltips never built, class values 498 computed and 96210 reused, 0 warnings. The longest stat computation took 85 ms; the longest frame while passing over nodes was 163 ms.
- The run calls PoV's own pointer methods. It does not check the real mouse (raycast, mouse wheel, dragging with a held button), the real Alt key, or how smooth it feels.
- Version 1.0.1 passed the same run under PoV 7.2.1 on 2026-12-07 (90 passed, 0 failed, 1 left out).
- Offline test program against the shipped DLL: core logic 90 checks, fingerprint 22 checks, 0 failed; binding against the PoV 7.2.1 and 7.3.0 DLLs with everything on and 8 patches accepted.
- Part of our players' setup since the evening of 2026-12-07, with PoV 7.3.0, and since 2026-12-09 with PoV 7.5.1. This page has no measurement from normal play yet; all numbers are from the automated run.
- Not checked: the raven nest of PoV 7.3.0 (class Raven's Shadow) and jewels in nest sockets. The test character has the class `JotunHeir`. Read from the code, PoV 7.3.0 runs at most one class computation per jewel in a nest socket in every stat computation, and the plugin does not reuse that one. Whether this is noticeable was not measured.
- Not measured: other characters and classes, a slower PC, a session on a dedicated server.

## Credits

- [Path of Valheiman](https://valheim.hexium.gg/mods/treextr/PathOfValheiman) by treextr. This is an **unofficial fix**, not affiliated with or endorsed by treextr. It ships no Path of Valheiman code and hooks into PoV at runtime.
- Icon rendered with the author's own tools.

## Download

Releases are on Hexium: https://valheim.hexium.gg/mods/Valheim_Senfdeckel/PoV_Tree_Trim

## Building

C# 5, compiled with `csc` from .NET Framework 4 by the `Build-*.ps1` script in this repository. The script expects a
local Valheim dedicated server with BepInEx (and Path of Valheiman where needed) in a `server` folder next to the
`Tools` folder this project came from; adjust the paths to build elsewhere. Offline tests, where present, are in `test/`.

## License

All rights reserved. The source is published for reading and reference; no permission is granted to copy, modify or
redistribute it. See `LICENSE`.
