# Character renders

Two images of a player's character, composited from pre-baked sprites like the
weapon builds: the **headshot** the trader screen shows, and a **full-body**
image. Nothing renders at runtime; the server stacks sprites by depth and sends
one picture. `Kitbash! / Character Test Render` renders the same character
directly in Unity and is the reference every bake is checked against.

## The two views

| | Headshot | Full body |
|---|---|---|
| Camera | perspective, field of view 12, clip 0.3-10 | orthographic |
| Model | at (0.01, -1.68, 2.0) from the camera, turned 180 | turned 185, in a fixed 1.4 x 2.2 m frame |
| Output | 500 x 500; each sprite rendered at 1000 x 1000 and halved | 788 x 1238 at 562.5 px per metre, the same way |
| Lights | the player icon's seven, scaled by 0.6 (`PlayerIcon.cs`) | the item icon rig, no shadows |
| Pose | armed if a weapon is carried, else empty hands | the held gun's pose (below), else empty hands |

The headshot matches the game's own (checked against its icon cache). The full
body is ours to frame. Its lights cast no shadows, so its pieces composite with
no gap between them. The frame runs from x -0.7 to 0.7 m and y -0.1 to 2.1 m in
the character's space (feet at 0), with room for a backpack and slung weapons;
the compositor returns the whole frame.

**Both views are fixed.** The pose, the camera and every attach rule are fixed,
so a piece always lands on the same pixels with the same depth. Sprites are
stacked with no offsets: the weapon compositor's 2D placement is not needed.
Under the headshot's perspective camera this is the only way that works, since a
piece cannot be shifted without changing how it projects.

**Poses.** The menu character has two: armed and empty hands (pistol equals
two-handed; throwable and melee equal empty hands). The game's headshot is armed
when anything is in the primary, secondary or holster slot, even though the
weapon is out of frame. Headshot pieces are baked armed only, since nearly every
PMC carries a weapon; full-body pieces in empty hands only.

## Pieces and variants

Every piece is baked once per view (and pose, for the headshot) and per variant.
A variant is a mesh or object set chosen by the rest of the outfit:

| Piece | Count | Variants |
|---|---|---|
| Head | 50 | base, under a full face cover |
| Body (upper) | 193 | base, under armor, under a vest-like armor / rig / backpack; hooded or not |
| Feet | 147 | one; some carry a pistol holster |
| Armor vest | 49 | one; some are vest-like |
| Rig | 105 | alone, over armor |
| Backpack | 48 | alone, over armor, over a rig, over both |
| Headwear | 151 | base, clipped; face shield and NVG hinges on / off; parts on its slots |
| Earpiece | 23 | base, clipped |
| Eyewear | 41 | base, clipped |
| Face cover | 132 | base, clipped |
| Armband | 39 | one |
| Gun in hand (full body) | 178 guns, 6 poses | the posed body pieces per pose; the gun's parts at its angle in the hand |

"Clipped" is the item's custom mesh, used while the outfit's clipping rules name
its type:

- a face cover clips hats and helmets, and visors unless it is a half mask;
- eyewear clips face covers and hats;
- headwear that is not a helmet clips headphones;
- an earpiece clips hats;
- a body suit can add rules of its own.

**Hood:** up unless headwear is worn, or a face cover that takes its place.

**Face shield:** down unless the item's first face shield is togglable and off.
**NVG:** down while its first togglable is on. These are the weapon compositor's
rules, unchanged.

**Headwear parts.** A helmet's parts (headsets, mounts, NVGs, visors) sit on its
slot bones as on a helmet icon. Each placement (a part on a given slot path) is
fixed, so each one is a sprite of its own. The bake enumerates them from the slot
tree, as `orientations.py` does for weapons; built-in armor inserts are never
drawn.

**The gun in hand.** The full body holds one gun in its right hand: the
primary, else the secondary, else the pistol. Nothing is slung on the back or
holstered: from the front those barely show, and a holster's place varies with
every pair of pants. The headshot never shows a gun.

Each gun type has a pose of our own (`data/poses.json`), laid out in
`Kitbash! / Pose Editor` by moving the gun and elbow handles in the scene:

| Pose | Gun classes | Reference gun |
|---|---|---|
| pistol | pistol | Glock 17 |
| smg | smg | MP5 |
| rifle | assault rifle, assault carbine, grenade launcher, special | M4A1 |
| shotgun | shotgun | MP-133 |
| machinegun | machine gun | PKM |
| marksman | sniper rifle, marksman rifle | SV-98 |

A pose places its reference gun: its right hand grip marker (`weapon_R_IK_marker`)
at `grip`, the barrel along `barrel`, the top of the gun toward `up`. That fixes
the right palm. The right arm reaches it with a two-bone solve, the elbow bending
toward `elbow`, the forearm taking half the wrist's twist; the fingers close on the
grip as the menu's armed pose (or its pistol pose, `hand: 1`) closes them. A pose
can also place the left hand (`left`: its palm, turn and an elbow point); without
one the left arm hangs as with empty hands. Every gun of the pose's classes is then
held by that same palm, so the body depends only on the pose, while each gun sits
by its own grip marker.

- **Body:** `Kitbash! / Bake Character Poses` bakes the full body once per pose
  with the arms posed, into `sprites/character/full-<pose>` and
  `data/character-full-<pose>.manifest.json`. Only pieces that move with a posed
  arm are baked there (skinned to an arm bone, or hung under one): every upper
  body suit, and the armor, rigs and backpacks whose straps reach the arms (726
  sprites, about 115 MB per pose). The compositor takes everything else from the
  full body.
- **Gun:** `Kitbash! / Measure Hand Grips` writes `data/hand-grips.json`, each
  pose's palm in the full body's frame and each gun's grip marker in its model's
  frame. A gun's model is turned by the palm's turn times the inverse of its
  marker's. `scripts/orientations.py --hands` walks every part each gun can carry
  from there, and `Kitbash! / Bake Hand Sprites` renders them at the full body's
  density, rendered at twice its output like its pieces, into `sprites/hands`
  (35,614 sprites, 178 MB as WebP). The 78 rifles share 22 grip angles; the count
  comes from how many parts each family carries, not grip noise.

**First person hands.** `Kitbash! / Bake Hands (all)` draws each top's hands as the
game shows them in first person, on its empty hands rig, in two poses (`back` and
`palms`, held up as when inspecting the hands): one finished picture per top and pose,
1920 px wide, in `sprites/fp-hands/<id>_<pose>.png`, listed in
`data/hands.manifest.json`; `python -m kitbash.character pack hands` turns them into
WebP. They aren't composited: every picture shares one frame. A top the game has no
hands model for (most bot and boss tops) is drawn from its own model instead, after the
hands, marked `"from": "top"`. How the camera, lights and poses are set up is in
`baker/Assets/Editor/KitbashHandsBake.cs`.

Suits rigged to another skeleton (the infected's, which has no Spine1, Ribcage
or Thigh2) bind each bone the player's skeleton lacks by path to its only bone of
the same name. A suit naming a bone the player's skeleton lacks even by name is
skipped.

## Runtime

Input, as a profile lists it:

```json
{"customization": {"head": id, "body": id, "feet": id},
 "equipment": [{"_id", "_tpl", "slotId", "parentId", "upd"}]}
```

1. Walk the equipment: worn items and their parts, and (full body) the gun in
   hand with everything on it.
2. Apply the outfit rules above to pick every piece's variant and hinge states.
   With a gun, its pose's bake replaces the pieces the arms move.
3. Look each piece up in the character manifest and composite it by depth
   (premultiplied colour, transmittance for glass), the same algorithm as
   `manifest.md`.
4. The gun goes through the weapon compositor with the hands sprite set, its root
   turned as in the hand, drawn at twice the output density and halved (colour
   averaged, depth the nearest of each 2 x 2 block), then depth-tested with the
   body as one more layer. Parts with no sprite at that angle are left off, as on
   icons; a gun that cannot be drawn leaves the hands empty. A gun reaching past
   the frame (a machine gun on the shoulder, a long rifle) is cut off at its edge:
   the image keeps its size. About 0.1 s more per image.

## Size

Headshot sprites only need pieces that reach the frame: heads, upper bodies,
armor, rigs, backpacks, head gear, and weapon parts near the shoulders. Feet and
most weapons are full-body only.

The full-body bake: 2,959 sprites (3,410 placements), 215 MB, with 136 feet
suits, 73 of them with a thigh holster. Full-body sprites are about the size of
headshot ones, piece for piece: the
frame is twice as tall but at half the density. Each view has its own manifest
(`data/character.manifest.json`, `data/character-full.manifest.json`) and sprite
folder (`sprites/character/headshot`, `sprites/character/full`).

The headshot bake: 2,822 sprites (colour and depth), 194 MB. The bake writes
PNG; `python -m kitbash.character pack [headshot|full]` then converts them to lossless WebP
(identical pixels, two thirds the size, about 25 s), which is what the
compositor reads.

To rebake a few pieces, not the ~15 min of every one:
`python -m kitbash.character subset <suit id | item tpl> ...` writes
`data/character.subset.json`; `Kitbash! / Bake Character Subset (both views)` bakes
only those into both views, merging into the existing manifests (an entry that now
bakes to nothing is removed), and deletes sprites no entry names any more; then pack
both views. Bake `(all)` when a change reaches every piece. Two placements of
one model at the same pose share a sprite, which folds about 6,000 attachment
placements (a helmet's colourways repeat every part).

**Sprites are halved before storing**, a quarter of the full-resolution size
(1.1 GB). Compositing at the output size against the test render differs by
3.5/255 on average, against 3.6/255 when compositing at full resolution and
halving after. The halved depth is the nearest of each 2 x 2 block.

**Glass** renders dithered, every other pixel opaque. At full resolution the
gaps let what is behind show through; halved, a lens becomes one translucent
layer, and since the depth buffer holds one depth per pixel, a lens drawn
before the face would hide it. A piece with more than 50 fully dithered blocks
is flagged `glass` (103 pieces: eyewear, visors, NVG lenses) and drawn after
everything else. The full body renders forward, where glass blends instead of
dithering; there a piece with over a quarter of its pixels partly covered is
glass (117 pieces). Thin opaque pieces can pass that test too, and drawing them
last does no harm. A head can pass as glass too (the eyes); among the glass, heads
go first, since a nose nearer than a lens would otherwise put the face after the
lens, under whatever behind the head the lens already covers (a bandana's tail).
Glass with something of its own behind it (a face shield over its helmet's lining)
would be one layer at the glass's depth, covering a face between them. So the bake
captures a piece with glass materials (`Transparent/*`, `EFT/Glass`) twice more: the
glass alone, as the game draws it over nothing, is the piece's sprite (`glass`), and
the piece with its glass hidden (`Hidden/KitbashNothing` swapped onto those slots) is
`<piece>_back`, its rect in the piece's `back`, which the compositor draws as an
opaque piece of its own. Its depth is drawn with the depth material put on each
slot by hand (`PlayerIcon.HidesSlots`), since shader replacement would draw the hidden
glass too. Most glass alone shows the game's dither and halves to half coverage; glass
that comes out solid over nothing (aviator lenses) is set to half coverage too.
Bodies that carry the face (Shturman's, Tagilla's) are worn with the empty head
`Wild_Head_nonMesh`. The game draws nothing for it, but the bake finds a knit
balaclava head in it, so `pieces()` never puts it in an outfit (`EMPTY_HEADS` in
`kitbash/character.py`). Composite time is about 0.2 s per headshot.

## Shadows between pieces

The headshot's lights cast shadows, and a piece baked alone casts none on the
others. Measured on the test kit (6B47, GSSh-01, 6B23-1, BlackRock, Pilgrim, ESS,
skull balaclava, three carried weapons): its 13 pieces composited by depth against
the same character rendered whole match in coverage exactly, are never darker, and
differ by 3.0/255 on average. 7.7% of pixels are brighter by more than 8/255,
nearly all on the armor collar under the head gear, the rest faint rims along
straps. Side by side the difference is hard to see. The first version leaves
cross-piece shadows out.

Two things the bake must do for pieces to agree with each other: re-skin every
skinned mesh on each render (in the editor skinning otherwise follows the
editor's frames, so a render right after a pose change shows the previous pose),
and keep texture streaming off so every piece samples full-detail textures.

## Open questions
- **Fingers on pistols.** The pistol grip's fingers sink slightly into some
  frames; at full-body size it goes unnoticed, so it stays.
- **Hands manifest size.** `data/sprites-hands.manifest.json` holds about 51 MB
  once loaded (the icons' holds 19 MB). Its icon framing fields are never read for
  guns in hand and could be dropped.
- **Headshot pose.** Whether unarmed profiles need the empty-hands pose, or the
  armed pose is close enough.
