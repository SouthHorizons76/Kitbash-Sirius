"""Character images composited from pre-baked sprites (spec/character.md).

Two views: the headshot (the trader screen's player icon) and the full body. A
profile's head, body and feet suits and worn items, each drawn from a sprite baked
alone in the view's fixed frame, stacked by depth. Every piece always lands on the
same pixels, so sprites are placed by their crop rect alone. Variants follow the
outfit:

- the head under a full face cover, the body suit under armor, a vest-like armor,
  a rig or a backpack, a rig over armor, a backpack over armor and a rig;
- the hood up unless headwear, or a face cover that takes its place, is worn;
- worn items' clipped meshes by the outfit's clipping rules;
- face shield and NVG hinges as on item icons.

The full body also draws the profile's gun in the right hand (the primary, else
the secondary, else the pistol). Each gun type has its own body pose
(data/poses.json): the pieces its arms move come from that pose's bake
(character-full-<pose>.manifest.json), the rest from the full body. The gun is a
weapon build from the hands sprite set, turned so its grip marker meets the pose's
palm (data/hand-grips.json), composited at twice the output density and halved,
then depth-tested with the body like any piece.
"""

from __future__ import annotations

import json
import logging
import math
from collections import defaultdict
from pathlib import Path

from PIL import Image, ImageChops, ImageMath

from .compositor import FAR, Compositor, KitbashError, _depth_test, _map_bands, is_on, qmul, unpremultiply

REPO = Path(__file__).resolve().parent.parent
log = logging.getLogger(__name__)

# Clipping types (bit flags): what a worn item's clipped mesh is for.
FACE_COVER, VISOR, HAT, HEADPHONES, HELMET = 1, 2, 4, 8, 16
WORN = ("ArmorVest", "TacticalVest", "Backpack", "Headwear", "Earpiece", "Eyewear", "FaceCover", "ArmBand")
# The gun held in the full body's hand: the first of these the profile has.
HANDS = ("FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster")
# Heads the game draws nothing for (Wild_Head_nonMesh): the bots whose upper body carries the
# face (Shturman's, Tagilla's) wear it. The bake still finds a mesh in it, a knit balaclava
# head the game keeps hidden, so it never goes in the outfit.
EMPTY_HEADS = frozenset({"5d5f8ba486f77431254e7fd2"})
# Bump when the same pieces come out stacked differently (pieces() or render()), so users that
# keep pictures by what they show draw them anew. 2: the empty head left out, heads before
# the other glass. 3: the infected pieces, drawn missing before.
COMPOSITE_VERSION = 3


MANIFESTS = {"headshot": "character.manifest.json", "full": "character-full.manifest.json"}


class CharacterCompositor:
    def __init__(self, view: str = "headshot", manifest: Path | str | None = None,
                 sprites: Path | str | None = None, slots: Path | str | None = None):
        if view not in MANIFESTS:
            raise KitbashError(f"unknown view {view!r}")
        self.m = json.loads(Path(manifest or REPO / "data" / MANIFESTS[view]).read_text())
        self.dir = Path(sprites or REPO / "sprites" / "character" / view)
        size = self.m["size"]
        self.size = (size, size) if isinstance(size, int) else tuple(size)
        self.slots = json.loads(Path(slots or REPO / "data" / "slots.json").read_text())
        self.view = view
        self._poses: dict = {}
        self._grips = None
        self._hands = None

    # -------------------------------------------------------------- guns ----

    def _pose(self, name: str):
        """A gun pose's manifest and sprite folder, or None if it was not baked."""
        if name not in self._poses:
            path = REPO / "data" / f"character-full-{name}.manifest.json"
            folder = REPO / "sprites" / "character" / f"full-{name}"
            self._poses[name] = (json.loads(path.read_text()), folder) if path.exists() else None
        return self._poses[name]

    def grips(self) -> dict:
        if self._grips is None:
            path = REPO / "data" / "hand-grips.json"
            self._grips = json.loads(path.read_text()) if path.exists() else {"poses": {}, "weapons": {}}
        return self._grips

    def held(self, equipment: list[dict]) -> list[dict] | None:
        """The gun in the hand as a build (the gun first, then everything on it), or
        None. Only the full body holds one."""
        if self.view != "full":
            return None
        # By slot: a profile hangs its gear from an equipment root, or from nothing.
        roots = {it.get("slotId"): it for it in equipment if it.get("slotId") in HANDS}
        weapons = self.grips()["weapons"]
        gun = next((roots[s] for s in HANDS if s in roots and roots[s].get("_tpl") in weapons), None)
        if gun is None:
            return None
        children = defaultdict(list)
        for it in equipment:
            children[it.get("parentId")].append(it)
        build, queue = [], [gun]
        while queue:
            it = queue.pop(0)
            build.append(it)
            queue.extend(children.get(it["_id"], []))
        return build

    def _gun_layer(self, build: list[dict]):
        """The held gun as one layer: (rect, premultiplied colour, depth) at the output
        density, placed in the full body's frame."""
        if self._hands is None:
            self._hands = Compositor(REPO / "data" / "sprites-hands.manifest.json", REPO / "sprites" / "hands")
        hands = self._hands
        g = self.grips()
        w = g["weapons"][build[0]["_tpl"]]
        palm = g["poses"][w["pose"]]["palm"]
        mq, mp = tuple(w["marker"]["q"]), w["marker"]["p"]
        # The model turned so its grip marker meets the palm, and where its origin lands.
        turn = qmul(tuple(palm["q"]), (-mq[0], -mq[1], -mq[2], mq[3]))
        off = _rotate(turn, mp)
        ox, oy, oz = (palm["p"][i] - off[i] for i in range(3))
        icon = hands.icon_rotation
        root_q = qmul((-icon[0], -icon[1], -icon[2], icon[3]), turn)

        fx, fy, fw, fh = self.m["frame"]
        k = hands.ppu  # sprite pixels per metre, twice the output's
        ax, ay = (ox - fx) * k, (fy + fh - oy) * k  # the model origin in the doubled frame
        # Parts with no sprite at this turn are left off, as on icons.
        build, _ = hands.drawable(build, root_q)
        left, top, right, bottom = hands.extent(build, root_q)
        tx, ty = 2 * math.floor((ax + left) / 2) - 2, 2 * math.floor((ay + top) / 2) - 2
        cw = 2 * math.ceil((ax + right - tx) / 2) + 2
        ch = 2 * math.ceil((ay + bottom - ty) / 2) + 2
        canvas, _, z = hands.compose(build, size=(cw, ch), origin=(ax - tx, ay - ty), root_q=root_q,
                                     with_depth=True)
        # Halved: colour averaged over each 2 x 2 block, depth the nearest of the four.
        colour = _map_bands(canvas, lambda b: b.reduce(2))
        quads = [z.transform((cw // 2, ch // 2), Image.AFFINE, (2, 0, dx, 0, 2, dy), resample=Image.NEAREST)
                 for dx in (0, 1) for dy in (0, 1)]
        near = ImageMath.lambda_eval(lambda a: a["min"](a["min"](a["a"], a["b"]), a["min"](a["c"], a["d"])),
                                     a=quads[0], b=quads[1], c=quads[2], d=quads[3])
        depth = ImageMath.lambda_eval(lambda a: a["z"] + a["float"](a["z"] < FAR * 0.5) * oz, z=near)
        rect = {"x": tx // 2, "y": ty // 2, "w": cw // 2, "h": ch // 2}
        return rect, colour, depth

    # ------------------------------------------------------------- outfit ----

    def pieces(self, customization: dict, equipment: list[dict], pose: str | None = None) -> list[str]:
        """The sprites a profile's image is made of. With a gun pose, the pieces its
        arms move come from that pose's bake, named "<pose>/<piece>"."""
        m = self.m
        items = m["items"]
        worn = {it["slotId"]: it for it in equipment
                if it.get("slotId") in WORN and it.get("_tpl") in items}
        children = defaultdict(list)
        for it in equipment:
            children[it.get("parentId")].append(it)
        posed = self._pose(pose) if pose else None
        pm = posed[0] if posed else {"bodies": {}, "items": {}}
        # Per worn slot, the posed entry when the pose baked one.
        prefix = {s: (f"{pose}/" if it["_tpl"] in pm["items"] else "") for s, it in worn.items()}
        entry = {s: (pm["items"].get(it["_tpl"]) or items[it["_tpl"]]) for s, it in worn.items()}
        body_prefix = f"{pose}/" if customization.get("body") in pm["bodies"] else ""
        body = pm["bodies"].get(customization.get("body")) or m["bodies"].get(customization.get("body"))
        head = m["heads"].get(customization.get("head"))

        armor, rig, pack = "ArmorVest" in worn, "TacticalVest" in worn, "Backpack" in worn
        vestlike = armor and entry["ArmorVest"].get("vestlike", False)
        armored = armor or bool(body and body.get("integratedArmor"))
        face = entry.get("FaceCover")
        full_mask = face is not None and not face.get("halfMask", False)
        headwear = entry.get("Headwear")

        rules = 0
        if face is not None:
            rules |= HAT | HELMET | (VISOR if full_mask else 0)
        if "Eyewear" in worn:
            rules |= FACE_COVER | HAT
        if headwear is not None and not headwear.get("helmet", False):
            rules |= HEADPHONES
        if "Earpiece" in worn:
            rules |= HAT
        if body:
            rules |= body.get("clipping", 0)

        out = []
        if head and customization.get("head") not in EMPTY_HEADS:
            v = head["variants"]
            out.append(v.get("faceCover") if full_mask and v.get("faceCover") else v.get("base"))
        feet = self.m.get("feet", {}).get(customization.get("feet"))
        if feet:
            out.append(feet["variants"].get("base"))
        if body:
            torso = "armor" if armor and not vestlike else "vest" if armor or rig or pack else "base"
            hooded = headwear is None and not (face is not None and face.get("blocksHood", False))
            hood = ("hood" if hooded else "nohood") if body.get("hooded") else "-"
            v = body["variants"]
            name = v.get(f"{torso}/{hood}") or v.get(f"base/{hood}")
            out.append(body_prefix + name if name else None)
        for slot, it in worn.items():
            # An armband fitted to the worn body suit's sleeve (ArmBandView), else its
            # first suit's fit, as the game falls back.
            by_body = entry[slot].get("byBody") if slot == "ArmBand" else None
            if by_body:
                pick = by_body.get(customization.get("body")) or next(iter(by_body.values()), None)
                if pick:
                    out.append(prefix[slot] + pick)
                    continue
            mesh = "-"
            if slot == "TacticalVest":
                mesh = "armor" if armored else "body"
            elif slot == "Backpack":
                mesh = "armorVest" if armored and rig else "armor" if armored else "vest" if rig else "body"
            got: list = []
            self._node(entry[slot], it, mesh, rules, children, got)
            out.extend(prefix[slot] + n if n else None for n in got)
        return [p for p in out if p]

    def _node(self, node: dict, it: dict, mesh: str, rules: int, children, out: list) -> None:
        h = "-"
        if "hinge" in node:
            h = "on" if self._hinge_on(it, node["hinge"], children) else "off"
        mesh = mesh if "meshes" in node else "-"
        mask = rules & node.get("clip", 0)
        v = node.get("variants", {})
        out.append(v.get(f"{h}|{mesh}|{mask}") or v.get(f"{h}|{mesh}|0"))
        parts = node.get("parts", {}).get(h, {})
        for c in children.get(it["_id"], []):
            sub = parts.get(c.get("slotId"), {}).get(c.get("_tpl"))
            if sub is not None:
                self._node(sub, c, "-", rules, children, out)

    def _hinge_on(self, it: dict, kind: str, children) -> bool:
        """As item icons: a face shield is down unless the first face shield in the
        item is togglable and off; an NVG is down while the first togglable is on."""
        def merged(n):
            yield n
            order = [s["id"] for s in self.slots.get(n["_tpl"], {}).get("slots", ())]
            kids = [c for c in children.get(n["_id"], []) if c.get("slotId") in order]
            for c in sorted(kids, key=lambda c: order.index(c["slotId"])):
                yield from merged(c)

        flag = "faceShield" if kind == "faceShield" else "togglable"
        first = next((n for n in merged(it) if self.slots.get(n["_tpl"], {}).get(flag)), None)
        if kind == "faceShield":
            return first is None or not self.slots[first["_tpl"]].get("togglable") or is_on(first)
        return first is not None and is_on(first)

    # --------------------------------------------------------- compositing ----

    def _load(self, name: str, back: bool = False):
        """(piece, colour, depth) of a sprite. back: a glass piece's back sprite, the piece
        without its glass (a face shield's helmet and lining), an opaque piece with its own
        rect (the piece's "back")."""
        m, folder = self.m, self.dir
        if "/" in name:
            pose, name = name.split("/", 1)
            m, folder = self._pose(pose)
        p = m["pieces"][name]
        if back:
            p = dict(p["back"])
            name += "_back"
        im = Image.open(folder / f"{name}.webp").convert("RGBA")
        im.load()
        r, g, _ = Image.open(folder / f"{name}.depth.webp").convert("RGB").split()
        k, z0 = m["depthScale"], m["depthOrigin"]
        z = ImageMath.lambda_eval(
            lambda a: a["float"](a["r"] * 256 + a["g"]) / k + z0 + a["float"]((a["r"] + a["g"]) == 0) * FAR,
            r=r, g=g)
        return p, im, z

    def compose(self, customization: dict, equipment: list[dict]) -> Image.Image:
        """The image, premultiplied."""
        n = self.size
        # The gun in the hand, in its pose; one that cannot be drawn leaves the hands
        # empty rather than the whole image undrawn. A gun reaching past the frame (a
        # machine gun on the shoulder) is cut off at its edge.
        build, gun, pose = self.held(equipment), None, None
        if build:
            try:
                gun = self._gun_layer(build)
                pose = self.grips()["weapons"][build[0]["_tpl"]]["pose"]
            except KitbashError as exc:
                log.info("gun %s not drawn: %s", build[0]["_tpl"], exc)
        names = self.pieces(customization, equipment, pose)
        layers = [self._load(p) for p in names]
        # a glass piece with something of its own behind the glass draws that apart, so a face
        # can come between them
        layers += [self._load(p, back=True) for p, L in zip(names, list(layers)) if L[0].get("back")]
        # A head with glass in it (the eyes) still goes before the other glass: a nose nearer
        # than a lens would otherwise draw it last, under a lens already over whatever lies
        # behind the head (a bandana's tail), so the face would never show through
        heads = {id(L[0]) for name, L in zip(names, layers) if name.split("/")[-1].startswith("head_")}
        if gun:
            layers.append(gun)
        if not layers:
            raise KitbashError("nothing to draw")
        canvas = Image.new("RGBA", n, (0, 0, 0, 0))
        zbuf = Image.new("F", n, FAR)
        tbuf = Image.new("L", n, 255)
        # Back to front by nearest depth: occlusion is the per-pixel test, this only
        # orders blending at edges. Glass goes last: the depth buffer holds one depth
        # per pixel, so a lens drawn early would hide a face drawn behind it later.
        def order(L):
            glass = L[0].get("glass", False)
            return (glass, glass and id(L[0]) not in heads, -L[2].getextrema()[0])

        for p, im, z in sorted(layers, key=order):
            box = (p["x"], p["y"], p["x"] + p["w"], p["y"] + p["h"])
            t = ImageChops.invert(im.getchannel("A"))
            colour, depth, trans = _depth_test(canvas.crop(box), im, zbuf.crop(box), z, tbuf.crop(box), t)
            canvas.paste(colour, box)
            zbuf.paste(depth, box)
            tbuf.paste(trans, box)
        return canvas

    def render(self, customization: dict, equipment: list[dict]) -> Image.Image:
        """The image, straight alpha."""
        return unpremultiply(self.compose(customization, equipment))


def pack(view: str = "headshot") -> int:
    """Converts a view's baked PNG sprites to lossless WebP, about two thirds the
    size with identical pixels, and removes the PNGs. Returns the number converted."""
    from concurrent.futures import ProcessPoolExecutor
    files = sorted((REPO / "sprites" / "character" / view).glob("*.png"))
    with ProcessPoolExecutor() as pool:
        return sum(pool.map(_pack_one, files, chunksize=32))


def _pack_one(f: Path) -> int:
    im = Image.open(f)
    im.load()
    # exact: keep colour under zero alpha; method 4 is within 2% of the smallest
    # output at a thirtieth of the time.
    im.save(f.with_suffix(".webp"), "WEBP", lossless=True, quality=50, method=4, exact=True)
    f.unlink()
    return 1


def pack_hands() -> int:
    """Converts the hands bake's PNGs (sprites/fp-hands, Kitbash! / Bake Hands (all)) to WebP at
    quality 90 and removes the PNGs. Unlike the sprites, each is a finished picture shown as
    it is, a 1920 px frame: about 150 KB this way against 950 KB lossless, the same to the
    eye. Returns the number converted."""
    from concurrent.futures import ProcessPoolExecutor
    files = sorted((REPO / "sprites" / "fp-hands").glob("*.png"))
    with ProcessPoolExecutor() as pool:
        return sum(pool.map(_pack_hand, files, chunksize=8))


def _pack_hand(f: Path) -> int:
    im = Image.open(f)
    im.load()
    im.save(f.with_suffix(".webp"), "WEBP", quality=90, method=6)
    f.unlink()
    return 1


def write_subset(ids: list[str]) -> Path:
    """Writes data/character.subset.json for Unity's Kitbash! / Bake Character Subset:
    head, body and feet suit ids and worn item templates, mixed."""
    path = REPO / "data" / "character.subset.json"
    path.write_text(json.dumps({"ids": sorted(set(ids))}, indent=2) + "\n", encoding="utf-8")
    return path


USAGE = """usage: python -m kitbash.character pack [headshot|full|full-<pose>|all|hands]
       python -m kitbash.character subset <suit id | item tpl> ..."""

if __name__ == "__main__":
    import sys
    args = sys.argv[1:]
    if args[:1] == ["subset"] and len(args) > 1:
        print(write_subset(args[1:]), "written; then Unity: Kitbash! / Bake Character Subset (every view),"
              " then pack all")
    elif args[:1] == ["pack"] and args[1:] == ["hands"]:
        print(pack_hands(), "hands pictures packed")
    elif args[:1] == ["pack"] and args[1:] == ["all"]:
        # every 2D view: the headshot, the full body and each gun pose's full body
        views = sorted(d.name for d in (REPO / "sprites" / "character").iterdir() if d.is_dir())
        print(sum(pack(v) for v in views), "sprites packed in", ", ".join(views))
    elif args[:1] == ["pack"] and (args[1:] in ([], ["headshot"], ["full"]) or args[1].startswith("full-")):
        print(pack(*args[1:]), "sprites packed")
    else:
        sys.exit(USAGE)


def _rotate(q, v):
    """v turned by the unit quaternion q (x, y, z, w)."""
    x, y, z, w = q
    vx, vy, vz = v
    # t = 2 * cross(q.xyz, v); v' = v + w * t + cross(q.xyz, t)
    tx, ty, tz = 2 * (y * vz - z * vy), 2 * (z * vx - x * vz), 2 * (x * vy - y * vx)
    return (vx + w * tx + y * tz - z * ty, vy + w * ty + z * tx - x * tz, vz + w * tz + x * ty - y * tx)
