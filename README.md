# PassiveSkillTreePlanter (PoE2)

An ExileCore2 plugin for Path of Exile 2 that overlays a planned passive tree on the in-game tree. Nodes you still
need to allocate, nodes you've allocated correctly, and nodes you've allocated that aren't in the plan are drawn in
different colours. Optionally it can click the nodes for you.

Ported from the PoE1 [PoE_PassiveSkillTreePlanter](https://github.com/Stridemann/PoE_PassiveSkillTreePlanter).

## Install

Put this folder in `ExileCore2/Plugins/Source/PassiveSkillTreePlanter` and start `Loader.exe`. HUD compiles it.

## Usage

1. In the plugin settings, open **Build Edit**, create a build and add trees to it:
   - **Import PoB build**: paste a Path of Building (PoE2) export code; every tree spec in it can be imported.
   - **Import pobb.in build**: paste a `https://pobb.in/...` link.
   - **Export current character / atlas tree**: saves what you have allocated now.
   - **+**: add a row and paste a PoB2 tree link (`https://www.pathofexile.com/passive-skill-tree/...`) or a
     comma separated list of node ids (prefix with `atlas:` for the atlas tree).
2. Pick the build in the **Passive Tree** / **Atlas Tree** tab and press **LOAD** on a tree, or use the small panel
   that appears while the passive tree is open.
3. Open the passive tree in game:
   - green: in the plan, not allocated yet
   - gray: allocated and in the plan
   - red: allocated but not in the plan

### Operate tree

Hovers and clicks the visible nodes until the allocation matches the plan. Refunds go first, then allocations in
an order the game accepts. Nodes off screen are skipped, so pan the tree and run it again. Hold the right mouse
button to stop. By default it leaves the pending changes for you to **Apply**; the *press Apply when done* setting
changes that.

### Campaign bonuses

Permanent campaign rewards such as *Fire Tattoo of Ngamahu* (+5 Strength or +5% Fire Resistance) show up among your
allocated passives. They aren't nodes of the passive tree, so by default the plugin ignores them: they aren't
drawn, counted as wrong, refunded by Operate tree, or saved by "Export current character tree". An allocated passive
counts as a bonus when it isn't in the tree data, or when its in-game name contains one of the configurable name
patterns (default `Tattoo`). Nodes that are part of the loaded tree are never filtered. The **Campaign bonuses**
settings tab lists what's being ignored on your character and why.

### Path editor

Click nodes to mark them; the plugin finds a short path connecting all of them and can save it into a build.

## Tree data

Rings are drawn on the game's own node elements. Connection lines, arcs and the path editor use the PoE2 tree
layout from [Path of Building (PoE2)](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2)'s
tree data. A copy of the 1_0 tree ships in `data/`. After a game patch, use the **Tree data** tab to download the
new version from GitHub or import it from a local PoB2 install. From 1_0 on PoB2 only ships `tree.lua` (no
`tree.json`); the plugin reads either and stores it as JSON.

The PoE2 atlas tree has no public data export, so it gets rings but no lines.

## License

Plugin code: WTFPL, same as the original plugin. `data/SkillTreeData.json` comes from Path of Building Community
(PoE2) under the MIT license, see `data/LICENSE-PathOfBuilding.md`.
