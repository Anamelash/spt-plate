# The physical model

This document describes how P.L.A.T.E. computes what it computes. It is written
for people who want to check the reasoning, argue with it, or retune it — not for
players deciding whether to install the mod. For that, read the
[changelog](../CHANGELOG.md).

Every constant named here lives in a config file and can be changed: server-side
values in `config.jsonc` next to the server mod, client-side ones in the F12 menu
or in `BepInEx/config/com.anamelash.plate.cfg`. Numbers in the text are the
shipped defaults, not hardcoded truths.

## Contents

- [Principle](#principle)
- [Notation](#notation)
- [Wound channel](#wound-channel)
- [Hitbox anatomy](#hitbox-anatomy)
- [Organs](#organs)
- [Spread](#spread)
- [Path through the body](#path-through-the-body)
- [Overpenetration and fragments](#overpenetration-and-fragments)
- [Penetration](#penetration)
- [Armor](#armor)
- [Behind-armor blunt trauma](#behind-armor-blunt-trauma)
- [Environment barriers](#environment-barriers)
- [Blood and trauma](#blood-and-trauma)
- [Ammunition normalization](#ammunition-normalization)
- [Calibration](#calibration)
- [What is deliberately not modelled](#what-is-deliberately-not-modelled)
- [Sources](#sources)

## Principle

Vanilla stores damage and penetration as per-cartridge constants and degrades
them by distance. PLATE treats those numbers as display values only. Everything
that matters is derived, at the moment of impact, from the projectile's physical
state and the geometry of what it hits.

The state carried through the whole pipeline is four values: mass `m`, diameter
`d`, velocity at impact `v`, and a deformable fraction `X`. Armor does not
"reduce damage" — it consumes energy, strips the projectile down to its core and
hands a modified state to the flesh model. The same four values then decide
the wound, the penetration, and what continues out the far side.

This is why the mod is sensitive to distance, barrel length and armor in ways
vanilla is not: they all act on the state rather than on a lookup.

## Notation

| Symbol | Meaning | Unit |
|---|---|---|
| `m` | projectile mass | g |
| `d` | diameter | mm |
| `A` | cross-section, `πd²/4` | mm² |
| `v` | velocity at impact | m/s |
| `E` | kinetic energy, `½mv²` | J |
| `X` | deformable fraction, 0 = solid AP, 1 = fully expanding | — |
| `L` | full wound channel length the projectile could cut | mm |
| `T` | path actually available inside the body part (the chord) | mm |
| `U` | specific energy on the impact area, `E/A` | J/mm² |
| `CoreAreaFrac` | hard core's frontal area as a fraction of the bullet's | — |
| `CoreMassFrac` | hard core's mass as a fraction of the bullet's | — |

## Wound channel

Damage is the sum of two mechanisms plus an energy ceiling.

### Depth

A projectile decelerating in tissue is dominated by quadratic drag, `F = ½ρC_dAv²`,
which gives exponential velocity decay and therefore a logarithmic penetration
depth:

```
L = GelDepthK · (m/A) · ln(v / v_stop) · (1 − ExpansionDepthFactor · X)
```

`m/A` is sectional density — the reason a heavy narrow bullet outreaches a light
wide one at the same energy. `v_stop` (default 50 m/s) is the speed below which
tissue is no longer being cut. Expansion shortens the channel and widens it,
which is the whole trade an expanding bullet makes.

A model linear in velocity was tried first and gave rifle rounds over two metres
of gelatin against a real ~0.7 m. The logarithmic form is not a curve fit, it
falls out of the drag law.

### Permanent cavity

Crushed tissue along the channel, proportional to the volume actually swept. The
channel is not one width from end to end: a projectile enters point-forward and,
if it is long enough and travels far enough, turns and goes on broadside.

```
A_nose = A · (1 + ExpansionAreaFactor · X)          expansion, from the moment of entry
A_side = max(A_nose, YawBroadsideFraction · L_b · d)  after the turn
PC     = (A_nose · min(P, N) + A_side · max(P − N, 0)) / WoundVolumePerHp
```

`P = min(L, T)` is the path actually travelled in this body part, and it holds
whether the projectile exits or stops inside: a bullet caught by bone still only
wounds the tissue it passed through.

`N` is the travel before the turn — `YawNeckCalibres · d` as a median, drawn
log-normally per shot in a raid (see [Spread](#spread)). `L_b` is the
projectile's length. See [Bullet length](#bullet-length) for where it comes from.

Two things fall out of the geometry rather than being written down. A round ball
comes out the same area whichever way it faces — the square around a circle is
1.27 times its area and a tumbling projectile averages three quarters of its
widest face — so buckshot has no broadside to turn into. And a fully expanded
bullet is short and blunt, so `A_side` never exceeds `A_nose` for it either.

### Bullet length

`L_b` is read twice — as the width of the channel past the turn, above, and as the
lever arm a barrier tips a projectile over with
([Yaw](#yaw-and-why-the-second-wall-costs-more-than-the-first)) — and no game
template carries it. Two sources, in this order.

**Published, when there is one.** The reference book may carry `LengthMm` per
cartridge, the same idiom as its `MassG` override and for the same class of
reason: what somebody measured outranks what the model works out. The server
reads it while normalizing, bakes the card's Damage through it, and publishes it
to the client per cartridge in `/plate/ammo-data` (`L`), so both halves compute
the same channel from the same number.

**Inferred, otherwise** — from the one thing always known about a bullet, how
much mass sits behind its calibre:

```
L_b = m / (A · ρ · f)
```

with `ρ` the mean density of a jacketed bullet and `f` how much of its bounding
cylinder it fills once the ogive and boat tail are taken out. That puts 7.62×51
M80 at 28.8 mm against a measured 28.9 and 5.56×45 M855 at 23.0 against 23.0.

The inference's limit is one density for every bullet on earth. That density is a
lead one, and a steel core is lighter for the same volume, so a steel-cored round
reads short: 5.45×39 7N6 at 20.4 mm against a measured 24.8, and 9×19 7N31 —
steel under an aluminium jacket, the lightest construction in the book — at 9.4 mm
against 13, which is **shorter than its own calibre**. At `L/d ≈ 1.05` the yaw
term calls that bullet a sphere and no barrier can ever turn it, while the raid
journal shows it keyholing. That is what the published field is for.

The rejected alternative was a mean density derived from the core fractions. Only
two dozen cartridges publish a core geometry; for everything else those fractions
are themselves inferred, and a density built on them would be a guess resting on a
guess. A measured length is a measured length.

Coverage is therefore **deliberately partial**, and what is not covered stays
inferred at the accuracy above — right to a fraction of a millimetre for a
lead-cored bullet, up to ~20% short for a steel-cored rifle round and ~30% short
for the extreme pistol case. Published entries at the time of writing: 7.62×51
M80 (28.9), 5.56×45 M855 (23.0), 5.45×39 7N6 (24.8), 7.62×39 PS (26.8), 9×19
7N31 (13.0).

One consequence is worth stating: a published length does not shrink when a
barrier strips a bullet's jacket, where the inference would have shrunk it with
the mass. That is the better of the two errors — a jacket-stripped core keeps
roughly the length of the bullet it came out of, and it is the mass-scaled
inference that would wrongly make it stubby — but neither is a measurement of a
deformed projectile, and nothing here models one.

### Temporary cavity

Tissue is elastic and survives being stretched slowly. Stretch only becomes
destructive above the classic high-velocity wound boundary, so the term is gated
by a sigmoid in impact velocity rather than switched on at a threshold:

```
eff(v) = 1 / (1 + exp(−(v − TcVelocityCenter) / TcVelocityWidth))
TC      = eff(v) · E · φ · (1 + TcFragBonus · frag) / TcEnergyPerHp
```

`φ` is the share of the projectile's energy left in this body part. The share of
the *path* is not the share of the *energy*: the same quadratic drag that gives
the logarithmic depth gives `v(s) = v · exp(−s/λ)` with `λ = GelDepthK · (m/A) ·
(1 − ExpansionDepthFactor · X)`, so energy falls off twice as fast as velocity
and most of it is spent in the first hand's width of tissue.

```
φ = 1 − exp(−2 · min(L,T) / λ)     projectile exits the part
φ = 1                              projectile stops in it (bone, lodged)
```

A rifle bullet crossing a 250 mm chest leaves about 80% of its energy behind, not
the 25% its share of the channel would suggest.

`frag` converts stretching into tearing — fragments puncture the stretched wall
of the cavity so the tissue no longer springs back — and it is **derived, not
read from the vanilla FragmentationChance field**. A bullet breaks up where it
turns broadside, because that is where the envelope takes the full load; it only
breaks if it is still fast enough there; and only the deformable share breaks —
a hard core never does:

```
v_neck = v · exp(−neck / λ)
frag   = X · (1 − CoreMassFrac)     if the turn comes inside the body
                                    and v_neck > FragVelocityThreshold
       = 0                          otherwise
```

The threshold sits at the bottom of the published 600–700 m/s band for
thin-jacketed ball, read at the tumble point rather than at impact. That one
rule reproduces the gelatin literature without a per-cartridge opinion: M193 and
M855 arrive at their turn above 700 m/s and shed their lead; the 7.62×39 PS has
already slowed to under 500 by its turn and comes through whole; a monolith has
nothing to shed; no pistol round is ever fast enough.

### Ceiling and the contact case

```
W = min(PC + TC, E / EnergyCapPerHp)
```

You cannot destroy more tissue than the energy delivered. The cap is what keeps
slow buckshot and light birdshot honest.

Below `v_stop` there is no channel at all; the remaining energy becomes a contact
bruise worth `E / EnergyCapPerHp`. Without this branch the logarithm goes
negative and the model produces nonsense at the low end.

**The smallest damage a hit deals.** Health in the game is counted in points, and a
fraction of one is below what it resolves: a raid's behind-armour blows came out at
a tenth of a point by the hundred, each a number on a record that changed nothing.
So a projectile hit's two components — the wound and the behind-armour blow — are
each judged on their own, and below the threshold (`Minimum hit damage`, 1 HP) a
component is no damage at all:

```
W' = W < W_min ? 0 : W        B' = B < W_min ? 0 : B        damage = W' + B'
```

The hit itself still happens — it is recorded, the armour pays for it — but a
component that is nothing brings nothing of its own with it. A wound cut to zero
opens no bleeding: the game rolls a bleed on the damage share plus the hit's
deltas, and the deltas alone (the mod's geometric chance among them) would bleed a
scratch that took no health, so both deltas go to zero with it. A blow cut to zero
neither winds nor hurts: no pain, no contusion, no internal bleed from the blunt
criterion — a plate that stopped five rounds at a tenth of a point each used to
leave a body with chest pain and an internal bleed and not a point of damage. The
two are not summed before the test — a 0.3 HP blow does not ride on a 5 HP wound,
and two 0.6 HP components do not make one point. A wound an organ zone made fatal
(the damage floored to what the part had left) is never cut, whatever the remainder.

### Vital zones

There is no multiplier by collider type. What makes a head or a neck hit grave is
the brain or the cord, and those are zones of the body like the heart
([Organs](#organs)): a round through the face that never reaches the brain's core
is a face wound, a round through the orbit that does is a brain wound, whichever
collider either entered. The head is several distinct colliders in EFT, and the
zones are what keeps helmet and head hits from being arbitrary.

## Hitbox anatomy

EFT's hitboxes are not organs, and nothing in the game says what each one stands
for. This section is the reading every zone rule in this document is written
against: which piece of a person each collider represents, and where inside it the
tissue that decides a wound lies. It is a fundamental part of the model, not an
implementation detail — a rule that cuts the liver out of a collider that is not
the abdomen is wrong whatever its arithmetic says.

The geometry is the rig's own, measured in raid (`hitbox-layout.log`, 2026-10-12):
27 flesh colliders on every character, plus one `ArmorPlateCollider` per plate
slot. All nominal sizes are in millimetres at unit scale. The frame is the
character's: *right* is their right.

Two conventions are used below. **"The inner X% of the nominal radius"** is the
core of the shape, measured from the centre: the outer (100 − X)% is a shell of
something else, and a projectile is inside the tissue named once it has gone
deeper than that shell. The brain is the inner 90% of the skull colliders, the
outer 10% being bone and scalp; the cervical cord is the inner 70% of the neck
colliders, the outer 30% being muscle and skin. **"A central strip of X% of the
width"** is a vertical band of that share of the box's nominal width, centred on
the box.

### Head (body part Head)

| Collider | Shape | Stands for | Rule |
|---|---|---|---|
| `ParietalHead` | capsule r 80, length 182 | The skull vault. | Brain in the inner 90% of the radius; the outer 10% is bone and scalp. |
| `BackHead` | capsule r 80, length 220 | The back of the skull and the top of the spinal cord, down to the cervical spine. | Brain in the inner 90%; the spinal cord in the inner 70%, the outer 30% being muscle and skin. |
| `Ears` ×2 | box 72 × 71 × 30 | The external ears, standing off the head. | No ballistic meaning: there is no wound worth scoring, and a through shot meets `ParietalHead` or `BackHead` next. Possibly relevant to what a helmet or a headset covers. |
| `HeadCommon` | sphere r 73 | The face: cheeks, cheekbones, nose, mouth. | — |
| `Jaw` | sphere r 50 | The chin and the mandible. | — |
| `Eyes` | capsule r 50, length 129 | Brow ridges, eyes, orbits, cheekbones. | — |

### Neck (body part Chest in the game)

| Collider | Shape | Stands for | Rule |
|---|---|---|---|
| `NeckBack` | sphere r 60 | The back of the neck with the cervical spine. | The upper spinal cord in the inner 70% of the radius; the outer 30% is muscle and skin. |
| `NeckFront` | sphere r 60 | The front of the neck: throat, trachea, the carotid arteries. | — |

### Thorax (body part Chest)

| Collider | Shape | Stands for | Rule |
|---|---|---|---|
| `RibcageUp` | box 233 × 194 × 310 | The ribcage. | The heart and the descending thoracic aorta (see [the zones](#the-zones)); the rest is lung. |
| `SpineTop` | box 226 × 17 × 325 | A thin plate over the back of `RibcageUp`. **Not the spine.** | A central strip of 15% of the width is the spinal column. |
| `LeftSideChestUp`, `RightSideChestUp` | box 89 × 190 × 11 | Thin plates on the sides of the ribcage, marking the armpits. | — |

### Arms (body parts LeftArm, RightArm)

| Collider | Shape | Stands for |
|---|---|---|
| `LeftUpperArm`, `RightUpperArm` | capsule r 74, length 297 | The upper arm. |
| `LeftForearm`, `RightForearm` | capsule r 45, length 290–320 | The forearm. |

### Abdomen (body part Stomach)

| Collider | Shape | Stands for | Rule |
|---|---|---|---|
| `LeftSideChestDown`, `RightSideChestDown` | box 223 × 184 × 154 | The left and the right half of the abdomen. | Right: the liver in its upper two thirds. Left: the liver's left lobe, the spleen and the abdominal aorta. |
| `RibcageLow` | box 213 × 28 × 325 | A thin plate in front of the two abdomen boxes. | Its role in the model is undecided. |
| `Pelvis` | box 200 × 200 × 280 | The pelvis and the lower abdomen. | Interpenetrates the two abdomen boxes by about half their height, so a through shot crosses the same tissue twice: the chord of the first crossing has to be accounted for, or the wound is scored twice. The aorta down to its bifurcation in the upper half, the iliac arteries in the lower front. |
| `PelvisBack` | box 200 × 50 × 280 | A thin plate over the back of `Pelvis`: the buttocks and the lower spine. **Not the cord.** | A central strip of 15% of the width is the lumbar and sacral spine. A hit there must never be an instant death: the cord ends above it, and what a lumbar wound costs is mobility, not life — paralysis of the legs ([Organs](#organs)). |
| `SpineDown` | box 220 × 13 × 325 | A thin plate over the back of the abdomen boxes, between `SpineTop` and `PelvisBack`. **Not the spine.** | The same as `SpineTop`: a central strip of 15% of the width is the spinal column. |

### Legs (body parts LeftLeg, RightLeg)

| Collider | Shape | Stands for | Rule |
|---|---|---|---|
| `LeftThigh`, `RightThigh` | capsule r 100, length 480–492 | The thigh, above the knee. | The femoral artery: a core running from front-medial at the hip to back-medial at the knee. |
| `LeftCalf`, `RightCalf` | capsule r 86–97, length 476–507 | The lower leg, below the knee. | — |

### Armour plate colliders

These are a separate collider class (`ArmorPlateCollider`), one per
`EArmorPlateCollider` slot, parented to bones named after the plate model
(`Plate_Granit_SAPI_back`, `Plate_Korund_chest`, …). The name says which slot the
fitted plate occupies, not what the plate looks like: a Korund chest slot measured
the same box, to the millimetre, as a Granit SAPI chest slot. Their geometry is
universal; only the slot is specific. They reuse flesh collider types and body
parts (`SpineTop`/Chest, `RibcageUp`/Chest, `RibcageLow`/Stomach), which is why
they are so easily read as flesh.

| Collider | Shape | Stands for |
|---|---|---|
| `SpineTop@Plate_*_back` | box 502 × 100 × 350 | The back plate. Grossly oversized in both area and thickness: the real plate has about half this area around the same centre. The thickness is evidently chosen so that the plate covers the abdomen and pelvis hitboxes in any pose. |
| `RibcageUp@Plate_*_chest` | box 386 × 93 × 310 | The front plate; the same exaggeration. |
| `RibcageLow@Plate_*_side_*` | box 223 × 240 × 65 | The side plates; the same exaggeration. |

### Which colliders armour attaches to

Armour reaches a hitbox by one of two mechanisms, and a collider's role follows from
which one names it. Soft armour — helmets, visors, mandibles, face covers, collars,
aventails and most panels of a vest — is attached **by collider type**
(`ArmorColliders.Contains(BodyPartColliderType)`): the collider stays flesh, and the
same surface serves the armour decision and the chord. Plates are attached **by slot
mask** on the plate colliders, which are never flesh. The panels of a plate carrier
are the exception that uses the plate's own mechanism: of the 347 built-in panel
templates in the SPT 4.1.5 database, 321 are named on flesh types and 26 — the
front and back panels of the Slick, Tactec, AVS, CPC, Banshee, TV-110/115, A18,
Strandhogg, MMAC and Stich Defense carriers — are named on the plate slot flag
itself, so the engine meets them in the same collision as the plate, right after
it. No template names both lists. Counted over every item template:

| Role | Colliders | Covered by |
|---|---|---|
| Armour only (12) | the `Plate_*` slot colliders | plates, and the panels of plate carriers behind them |
| Flesh only (8) | `LeftForearm`, `RightForearm`, `LeftThigh`, `RightThigh`, `LeftCalf`, `RightCalf`, `LeftSideChestUp`, `RightSideChestUp` | nothing: no armour template names them. The chest's side skins are the flank between armpit and the abdomen's side boxes; the model lets a flank panel named on the latter reach up to them (rule 7 below). |
| Flesh and soft armour (19) | head: `ParietalHead`, `BackHead`, `Ears`, `Eyes`, `HeadCommon`, `Jaw`; neck: `NeckFront`, `NeckBack`; torso: `RibcageUp`, `RibcageLow`, `SpineTop`, `SpineDown`, `LeftSideChestDown`, `RightSideChestDown`; `Pelvis`, `PelvisBack`; `LeftUpperArm`, `RightUpperArm` | helmets and their side pieces (`Ears` is named only by those), visors (`Eyes`, `HeadCommon`), mandibles (`Jaw`, `NeckFront`), collars and aventails, vest panels, groin panels, shoulder panels |

So the `Ears` boxes exist for armour, not for wounds; a visor or a mandible is the
armour of the head zones, and a round that defeats it enters `Eyes` or `Jaw` in its
post-armour state and is then tested against the brain like any other.

### How a hit is computed through these colliders

The rules the implementation follows, numbered so code and tests can cite them.

1. **The entry collider decides armour and nothing else.** A plate collider gives
   the plate that was struck, the point and the angle on its surface, and the
   block-or-pierce decision with the projectile's state after it. A flesh collider
   does the same for the soft armour attached to its type (helmets, visors,
   mandibles, vest panels are attached by collider type and have no geometry of
   their own), and is also where the flesh starts. The wound is measured from the
   **flesh entry**: for a flesh collider the entry itself; for a plate, the first
   point along the ray where any flesh collider is entered, in whatever body part
   that flesh belongs to — the back plate hangs over the pelvis, and what it covers
   there is the abdomen. The gap between a plate and the body is not tissue. A
   pierced plate with no flesh behind it on the line is no wound.
2. **The pool is the flesh's.** When the flesh behind a plate belongs to another
   part than the plate's, the hit is delivered to that part: the body part argument
   of the engine's `ApplyShot` is rewritten on the way in, so armour, damage,
   bleeding and the hit ledger all follow.
3. **The chord** runs from the flesh entry to the farthest exit among the flesh
   colliders of that part. Plates never count. The part is one solid volume and
   its thin skins — `SpineTop` over the ribcage, `SpineDown` and `RibcageLow` over
   the abdomen, `PelvisBack` over the pelvis — are not bodies of their own: a round
   that enters one of them enters the volume, and its chord runs to the volume's
   far side.
4. **Zones are the body's, not the collider's.** The channel, from the flesh entry
   and for its length within the part's flesh (the chord of rule 3; past it the
   round is in another part, whose zones its own hit there tests — a channel run
   on past an arm's 25 mm found the spine 300 mm further along the line), is
   tested against every zone of the body ([the zones](#the-zones): heart, liver,
   spleen, aorta, femoral and iliac arteries, the cord, the lumbar spine, the brain,
   the cervical cord). Nearest first, so the first lethal
   one is the one that killed. A lethal zone of the pool the wound lands in floors
   that damage and, outside the head and chest, continues to the chest as a
   central wound. Colliders overlap, so the chord of one part can already run
   inside another part's zone — the neck's `NeckBack` (the chest's pool) and the
   skull's brain core: a lethal zone of another part leaves the entry wound as it
   is and delivers the death to the zone's own part as a damage event of its own
   (the head or the chest directly, any other part through the chest). A severity
   multiplier is taken only from zones of the wound's pool, and so is the organ
   the hit ledger names on the hit; organ bleeding is charged to the organ's own
   pool wherever the entry was. Only a hit the engine applies tests zones: a
   back-face hit is discarded whole (`ApplyHit` takes forward hits only), so it
   opens no bleed and spends none of the shot's memory of what it crossed.
5. **A continuation inside the same part is not a second wound.** The child the
   engine spawns when a round leaves one collider and meets another of the same
   part of the same body — the skin of the back, the pelvis the abdomen boxes
   overlap — deals no damage, rolls no bleeding and tests no zone: the tissue was
   paid for at the first entry, and the zones were tested along the part's chord
   then. The part a hit continues in is the flesh its wound path lands in, not the
   part the collider is filed under: a round leaving the pelvis into the back
   plate's box, whose flesh along the shot is the abdomen's, is the same crossing.
   Leaving one box of a part through its back face does not end the crossing
   either: the child of that exit carries it on, so a round out of an abdomen half
   and into the pelvis behind it is still the wound it was — the chord of the entry
   already ran to the part's farthest exit on that line.
   The armour named on that collider — a back panel, met from inside — still pays
   its durability (the engine's decision stands), and it loads no body: the round
   leaves the body through it and pushes it away, so a stop or a pierce from inside
   is a complete BABT answer of nothing, not a refusal. The hit ledger writes no
   row for it unless armour was met.
6. **The panel behind a pierced plate is the second layer, whichever way the
   template names it** (see above). A panel named on the plate slot is iterated
   by the engine in the plate's own collision, after the plate, and the model's
   decision runs for it there with the projectile as the plate left it — mass,
   calibre, velocity, deformation. A panel named on flesh types would be met by
   the engine only one collision later, on the flesh collider behind the plate;
   the model decides it in the plate's collision instead, against the flesh
   collider the ray enters first and with the same post-plate state, and marks
   the projectile as having paid it, so the engine's own call for that panel on
   the next collision decides nothing, blocks nothing and wears nothing. Either
   way the panel's pierce thins the round before the wound is measured, its
   block leaves no wound and only its own blunt trauma, and its durability is
   charged once. The child a pierced plate spawns leaves with the post-armour
   speed: it is in the gap, the body still ahead of it, and the body's exit is
   drawn on the flesh collider's own collision.
7. **A panel protects the face of the torso it is named for.** The engine applies
   the panel named on whichever collider type the round touched first, and tells
   the back and the flanks from the front only by the thin skins laid on the
   volume boxes: `SpineTop` (17 mm) on the back of `RibcageUp`, the side skins
   (11 mm) on 89 of its 233 mm of height; at the abdomen the volumes are the two
   side boxes and the skins are `RibcageLow` in front and `SpineDown` behind;
   `PelvisBack` lies on the pelvis. Whatever enters a volume box past its skins —
   over the shoulder from behind, through the flank above the side skin, through
   the bottom — the engine reads as a hit on the box's own type, and the front
   panel answers a round in the back. Here the **face entered** decides, read from
   the entry point's position in the box (width and depth; height does not
   decide — a round through the top face is a front or a back hit by where on the
   top it came in): the panel type is the skin of that face, as if the skins were
   complete. What lies on a face is read off the rig itself, from the flesh boxes
   around the one entered, each measured on its axes (`TorsoFacing.SkinOnFace`):
   a skin whose near surface sits at the face plane answers for the face (the one
   covering most of it when several do); a face that another volume of flesh
   abuts is the middle of the body and no panel lies there (a round entering
   there came out of the other half); a face that is the body's surface with no
   skin on it answers to the box's own type. No table of faces exists to drift
   from the rig. On the rig as it is: `RibcageUp`: front → `RibcageUp`, back →
   `SpineTop`, flank → `Left/RightSideChestUp`, and since no template names
   those, the flank panel named on `Left/RightSideChestDown` extends up to the
   armpit (`FlankFallback`, the one rule about worn items); the abdomen's side
   boxes: front → `RibcageLow`, back → `SpineDown`, outer flank → themselves,
   the inner face where the two halves abut → nothing; `Pelvis`: back →
   `PelvisBack`, every other face → `Pelvis`, as the engine itself reads the
   groin flap. Skins, capsules and the head answer to their own type. A panel the
   engine iterated that is not
   named on the face entered is **not met**: it decides nothing, wears nothing,
   mitigates nothing; the panel of the face entered that the engine did not
   iterate is decided the way the panel behind a plate is (rule 6) — against this
   flesh collider at the entry, paid and worn there. Behind a plate the same rule
   names the panel of the flesh the ray enters.

## Organs

There is no heart among BSG's hitboxes, but there are shapes in the right places,
and an organ is a share of one. Which collider stands for what is fixed in
[Hitbox anatomy](#hitbox-anatomy); where in it each organ lies is the table below.
Lungs get no zone of their own, because nearly the whole ribcage is lung and a
multiplier on everything is a multiplier on nothing — in the AIS table one lobe of
lung *is* the reference the other zones are scored against, so it is already there
at 1.0.

### The zones

A box zone is a share of a flesh box along its three axes, written the way the
config writes it: **w** from the character's own left (0) to their right (1), **h**
from the top of the box, **d** from its front face. Sizes are the rig's flesh boxes
(`hitbox-layout.log`, 2026-10-14): `RibcageUp` 310 × 233 × 194 (width × height ×
depth), each abdomen half 154 × 223 × 184 side by side with the seam on the midline,
`Pelvis` 280 × 200 × 200, `PelvisBack` 280 × 200 × 50, the back skins 325 wide and
13–17 thick, the thighs capsules r 100. Placement follows the surface projections
of the organs in Gray's Anatomy (41st ed., "Thorax", "Abdomen", "Lower limb") and
Netter's atlas.

| Zone | Where | Geometry | Anatomy it stands on | Class |
|---|---|---|---|---|
| heart | `RibcageUp` | w 0.27..0.59, h 0.35..0.80, d 0.10..0.60 → ~99 × 105 × 97 mm, 1.0 l | middle mediastinum: 2nd costal cartilage to 5th intercostal space, two thirds left of the midline, from ~2 to ~11 cm behind the sternum; the heart itself is ~12 × 9 × 6 cm | cardiac |
| aorta | `RibcageUp` | w 0.43..0.51, h 0.30..1.00, d 0.72..0.88 | descending thoracic aorta, left-anterior to the bodies of T4–T12, 2–2.5 cm across | vessel |
| liver | `RightSideChestDown` | upper two thirds, whole width and depth (`Organ: liver height share`) | right upper quadrant under ribs 5–10, the dome under the diaphragm | organ |
| liver (left lobe) | `LeftSideChestDown` | w 0.65..1.00, h 0.00..0.50, d 0.00..0.60 | the left lobe reaches the left midclavicular line | organ |
| spleen | `LeftSideChestDown` | w 0.00..0.45, h 0.00..0.40, d 0.45..1.00 → ~69 × 89 × 101 mm | left upper quadrant under ribs 9–11, posterolateral; 12 × 7 × 4 cm | organ |
| aorta | `LeftSideChestDown` | w 0.88..1.00, h 0.00..1.00, d 0.70..1.00 | abdominal aorta, left-anterior to L1–L4 | vessel |
| aorta | `Pelvis` | w 0.43..0.51, h 0.00..0.50, d 0.70..0.85 | down to the bifurcation at L4 | vessel |
| iliac | `Pelvis` | w 0.42..0.58, h 0.50..1.00, d 0.00..0.50 | common and external iliac arteries either side of the midline, towards the inguinal ligament | vessel |
| femoral | `Left/RightThigh` | a core of r 15 mm: the capsule's segment with its hip end 0.65 r off the axis front-medially and its knee end 0.5 r back-medially | the femoral triangle in front and medial below the inguinal ligament, the adductor canal in the middle third, the adductor hiatus into the popliteal fossa | vessel |
| spine | `SpineTop`, `SpineDown` | a central strip of 15% of the width | vertebral bodies ~4.5 cm and the canal ~1.5 cm: 15% of 325 is 49 mm | cns |
| lumbar | `PelvisBack` | the same strip | below the conus medullaris (L1–L2): the cauda equina | mobility |
| brain | `ParietalHead`, `BackHead` | the inner 90% of the radius | skull 7–8 mm plus scalp | cns |
| cord | `BackHead`, `NeckBack` | the inner 70% of the radius | the cervical canal under the occiput | cns |

"Medial" and "front" on a thigh are the limb's own, not the character's: lateral
is the character's right with the thigh's long axis taken out of it, front the
third direction, so a seated thigh — running forward — has its front facing up,
as it does.

What a zone costs follows from its **class**, not from its name: **cns** — through
is death; **cardiac** — death by depth, and traumatic arrest from a cavity beside
it; **vessel** — a channel across any of the zone (the vessel and its sheath) has
opened it, and it bleeds rather than kills; **organ** — it bleeds by how much of it
was involved, takes its severity, and can be avulsed; **mobility** — the lumbar
spine, whose cost is the legs and nothing else: no multiplier on the wound,
whether the channel crossed it or the cavity reached it.

The zones belong to the body, not to the collider that was entered. They are
built from the body's flesh colliders at the moment of a hit (plate colliders
never contribute) and the channel is run against all of them from the flesh
entry, nearest first. Which local axis of a box runs across the body is not a
constant, so it is resolved then: the axis nearest the character's own up is
height, the one nearest their right is width, the remainder is depth. The same
comparison gives the sign, which is what keeps the liver on the body's own right
when the target turns around. The strip of a back skin is cut along its width,
the liver along the height of its box, a core is the same capsule or sphere with
a smaller radius.

**Direct hit.** What decides it is how far the channel ran *inside* the zone
against how deep the zone is:

```
path_in_zone > depth_zone / 2
```

That is the distinction the trauma scales draw: a tangential wound of the
myocardium that does not breach the endocardium is survivable, a perforated
ventricle is not. The spine strips are the exception — 13–50 mm of collider standing
for the column has no half-depth to be short of: a channel that runs a third of the
strip's thickness inside it (`Organ: spine strip crossing share`) has been through
the column, whether it came out the far side or stopped in the bone. A ray that
clips the strip's corner runs a millimetre of it — a graze of the bone, not a
transected cord — and the raid that counted those as through had a dead body for
`PC 0/0 mm`. The brain has a depth of its own: a channel 20 mm into the core, past
the skull, is death, and one that stops short earns the brain's severity by how
far in it got. The cervical cord runs down the middle of its core, so the channel
has to reach past half the core's span. The lumbar strip is crossed the same way
the cord is and is **never lethal**: the cord has ended above it (the conus
medullaris, L1–L2), and what is left below is the cauda equina, whose transection
is paraplegia. Mobility below the lesion is lost — **a game effect of the mod's own,
never a fracture, never healed in the raid** (`Lumbar paralysis`): the body goes
down at once and stays down, crawls at a limited speed, neither sprints nor jumps.
A fracture is a broken limb bone and comes only from a hit on a limb; the bone
broken here is the spine, and no splint holds it. The effect sits on the stomach
(the lesion's part), shows in the health panel with its own icon, is critical, and
is not restorable, so the profile never stores it. Off for the player by default
(section 7) — it is the end of a raid in all but name — on for bots. It carries no
severity: what the spine below the cord costs is the legs, not more damage to the
abdomen's health, and a cavity that only reached it costs nothing at all.

What keeps the body down is the game's own gate: standing up from prone asks
whether there is room to stand at the target height (`CanStandAt`), which the game
already answers "no" to while someone treats themselves lying down. Paralysis
answers it the same way for every height, so the stand key, a door and a ladder
all leave the body where it is, and movement while prone — a separate gate — stays
open. A bot is kept down at the one call every stand-up in the AI passes through
(`BotLay.GetUp`), with no exception: a broken leg lets a bot rise to throw a
grenade, a paralysed one does not.

Going down is the game's question too, and it is asked the other way round:
whether a man could choose to lie down here (`CanProne`) — not while sprinting is
disabled or he is healing, on level ground, with room for his length ahead and
behind. A bot in cover by a wall answers no to the last, the prone setter drops
the request without a word, and a paralysed bot went on standing. Legs that are
gone do not ask: for a paralysed body the answer is always yes, and it folds where
it stands, against the wall if need be. The one refusal left is the game's own
simplified skeleton for a bot far from the camera, which takes no pose at all;
until it is the full one, the bot is held still — its path stopped, its mover
paused — and the lay is tried again every half second.

**Cavity reach.** The channel can miss an organ and the stretch still reach it.
The cavity radius comes from the energy given up per unit length:

```
dE/dx = π · r² · σ
```

One constant, tied to published gelatin diameters: 7.62×51 lands near 60 mm of
radius and 9×19 near 30. Overlap is how far that reaches into the zone,
normalised on the narrowest way across it — the cord's strip is 49 mm wide and
17 mm thick, and it is the 17 that a cavity has to sweep to engulf it; for a core
it is the core's radius.

The stretch is not even across the cavity: the tissue next to the channel is driven
farthest, the tissue at the cavity's wall barely moves. So the severity a cavity
brings is weighted by the zone's distance `d` from the channel against the cavity's
radius `r`:

```
K_cavity = 1 + (K − 1) · overlap · (1 − (d/r)²)
```

One on the channel, none at the wall. A zone the channel entered (and did not go
through) is at distance zero and keeps the whole of its overlap. The quadratic
weight is a deliberate simplification of the radial strain field — the published
profiles give the cavity's size, not the strain at each radius inside it; it is
the simplest falloff that is full on the axis and vanishes at the wall, with no
constant of its own. It weights the severity only: the bleed an organ opens and
the chance of cardiac arrest still go by overlap.

**Severity** comes from the ratio of AIS squares against one lobe of lung: heart
and mediastinum 2.8, cord 2.3 (the cervical cord the same; the lumbar spine has
none — see above), liver 1.8, brain 3.0 for a channel that stopped short of the
lethal depth.
Squares, because AIS is an ordinal scale and two moderate wounds must stay lighter
than one severe. A multiplier is applied once per hit, the largest among the zones
that belong to the pool the wound lands in; a zone of another pool reached along
the way reports, bleeds and can kill, but does not multiply damage it does not
own.

**Death is dealt as damage**, never as a scripted kill. A fatal zone raises the
hit to what the body part had left — a floor, not a replacement, so a category
multiplier cannot save a pierced heart and the ordinary calculation still wins
where it is larger. Everything downstream then works by itself: the kill is
attributed to the shot, and the kill feed, the statistics and other mods all see
an ordinary hit. The game only dies of head or thorax, so a fatal wound in the
abdominal pool reaches the chest as a second damage event of its own — which is
anatomically the honest reading anyway, since a severed cord or a torn vena cava
kills the brain that stops being supplied, not the abdomen.

**Rolls.** A cavity that passed beside the heart can still stop it, and the liver
can be torn off its ligaments; neither is certain, and both need rifle velocities
— they are scaled by the same high-velocity sigmoid the temporary cavity uses, so
a pistol practically never does either. One organ is several collider boxes, so
the draw is made once per shot per organ and re-tested against each meeting: that
comes out at the best chance the shot ever had, rather than at two rolls or at
whichever box came first. The spleen is avulsed on the same roll against its own
size (half its span, 60 mm) — but a spleen torn at its hilum opens the splenic
artery and vein where they leave the trunk, which is a bleed at the full organ rate,
not a death on the spot.

**Bleeding from a zone.** The rates are at resting pressure; the pressure and the
clot take them down from there ([Flow](#flow), [Hemostasis](#hemostasis)). An opened
liver bleeds internally at `Organ: internal bleed` (3 ml/s): grade V liver injuries
in swine bled about 90 ml/kg in the first untreated hour with the pressure held up by
infusion (Holcomb), some 1.75 ml/s on average for a man, and 3 at resting pressure.
It is a torn organ, so its clot seals it completely. The aorta and a cardiac wound
bleed the cardiac output at rest (`Cardiac output at rest`, 85 ml/s): an opened aorta
is the output with nothing to stop it — the circulation collapses within about a
minute with two thirds of the volume still in the body, which is why the aorta is a
vessel and not a lethal zone (a channel *through* it is a lethal zone of the heart's
mediastinum). The spleen bleeds a share (0.15) of what its torn hilum bleeds: the
splenic artery carries ~0.3 L/min at rest, opened up by the open vessel gain that is
17.5 ml/s, so ~2.6 ml/s for a lacerated spleen and the full 17.5 for one torn at the
hilum. Femoral and iliac arteries are external: a
channel across one makes the heavy bleed of that wound certain and sets it at the
femoral rate (23 ml/s, see [Open vessels](#open-vessels)) — the mod opens it itself rather than
leaving it to the game's roll, which a chance of one does not make certain, and a
part already bleeding heavily has its bleed re-rated to the artery's (the player's
own bleeding chance still applies); a tourniquet still reaches the femoral,
nothing reaches the iliac. Only the channel opens an artery — a temporary cavity
stretches an elastic vessel and rarely transects it. This replaced a 40% roll on
any heavy bleed from a thigh or the pelvis, which could not tell the inside of the
thigh from the outside.

The rules live in one place (`CriticalZoneDecision`), a pure function of the zones
the channel met, the shot's memory and the switches; the patch only carries out
what it decided.

## Spread

Two identical-looking hits differ, and the difference has to come from where it
comes from in reality rather than from a multiplier of `N(1, σ)` on the result.
Everything here is drawn once per projectile and carried through overpenetration
children with the travelled distance taken off, so a bullet that turned in an arm
arrives at the chest already sideways.

- **Where it turns** — log-normal about the cartridge's median. Log-normal
  because a neck cannot be negative and its published spread is multiplicative:
  one cartridge's neck length varies twofold in gelatin. This is the single most
  variable quantity in wound ballistics, and it is why the same round behaves
  differently in an arm and in a chest — not because a die was rolled, but
  because the channel is a different length.
- **Tissue** — ribs, cartilage and diaphragm are not gelatin, so the channel
  length and the energy left behind move together by ±15%.
- **Where the organs are** — the game has one skeleton and people do not, so the
  zones shift sideways per shot. That turns "hit the heart" from a step at the
  edge of a box into a gradient.

Armour is deliberately outside all of this. It has its own probability band
around the ballistic limit, and mixing the two would leave the certification
tests meaning nothing.

## Path through the body

Damage depends on how much body the projectile actually crossed, so a graze must
not be a torso hit.

EFT's hitboxes are a mix of volumes and thin skins — measured in game, `SpineTop`
is about 17 mm thick and `SideChestUp` about 11 mm, while `HeadCommon` is a sphere
of 73 mm radius. Using a single collider's thickness therefore gives absurd
results depending on which skin the ray happened to enter.

Instead the body is treated as solid between its outer surfaces. From the flesh
entry the model casts back through **every flesh collider** belonging to the same
body part and takes the farthest exit surface:

```
T = distance from the flesh entry to the farthest exit among the flesh colliders of that body part
```

Plate colliders never take part: a plate is armour geometry, and it stands
30–100 mm proud of the body it covers. A hit on a plate is measured from where
the ray first enters flesh behind it — in whatever part that flesh belongs to —
and the gap is not tissue (Hitbox anatomy, rule 1). The projectile the engine
spawns behind a pierced plate is born in that gap and leaves with the speed the
armour left it, not with a body-exit speed: it has crossed nothing yet. It meets
the flesh collider as a continuation of the part whose flesh the plate hit was
measured on (rule 5), deposits nothing there, rolls no second bone, and only then
is its exit from the body decided. If the back-ray misses — a
tangential clip — the chord falls back to a minimum of two calibers rather than to
a table of thicknesses: a graze should be a graze.

The engine spawns a child whenever a round leaves a collider, so a round through
the pelvis leaves the `Pelvis` box and meets `PelvisBack` as a new hit. That is
the same tissue twice — the chord above already ran to the far skin — so a
continuation inside the same part of the same body deals no damage, rolls no
bleeding and tests no zone; the armour on the collider it meets (a back panel,
from inside) still pays its durability and loads no body (Hitbox anatomy,
rule 5).

## Overpenetration and fragments

Whether a projectile exits is decided by physics, not by a penetration rating:

```
exit ⟺ L > T and the projectile was not stopped by bone
```

The bone roll is shared with the fracture roll, so a bullet stopped by a femur and
a femur fracture are the same event rather than two independent dice.

A projectile that exits leaves with the velocity the drag law gives it:

```
v_out = v · exp(−T / λ),   λ = L / ln(v / v_stop)
```

and whatever it hits next is evaluated from that state. Nothing is zeroed by
game-logic special cases.

Fragmentation splits the parent's mass rather than inventing damage: each fragment
carries `share/n` of the mass, its diameter follows from the cube root of that
mass, and it is then an ordinary projectile with its own state. Fragments too
small to matter deposit their energy locally instead of spawning. Total damage
therefore stays inside the parent bullet's energy budget. Where in the part the
bullet broke up is not knowable, so a fragment is priced against half the remaining
chord — the midpoint is the only answer that does not invent one.

**Both of these are handed over at the moment the child is created**, for the reason
set out under "Environment barriers": the engine builds a projectile's entire
predicted trajectory when it is born, from the arguments it is born with, and
overwrites its velocity out of that table on every tick afterwards. A speed written
into a child after the fact survives until that child's first tick. Inside a person
this hid well — the next collider is usually met within that same tick, and the
impact interpolation returns almost all of it — and at the far end of a
through-and-through it was total: a bullet that had crossed a torso arrived at the
next thing it hit having paid nothing for the first. So the exit speed goes into the
spawn arguments, and for a fragment so do its mass and calibre, which additionally
gives the engine's own drag the fragment's sectional density instead of the parent
bullet's. A projectile that does not get out, and a fragment under the mass floor,
are launched at a speed that drops them where they were born rather than at zero: a
spawn with no speed has no direction either, and the whole trajectory is built from
direction × speed.

## Penetration

Penetration is rescaled from the template value by the ratio of energy densities
between the actual impact and the cartridge's own muzzle conditions:

```
pen = pen_template · (m·v²/d²)_impact / (m·v²/d²)_muzzle
```

This keeps the relative ordering of cartridges that BSG established while making
the number respond to range, barrel length and anything the projectile has been
through. It is stateless — computed per forward hit, never accumulated.

## Armor

Armor is an obstacle with material properties, and the projectile has to defeat it
with specific energy.

### Threshold

### The ballistic limit

Where the item resolves to a real thickness and a real material — which is every
piece of armor the reference book covers — the question is not whether a specific
energy clears a threshold. It is whether the projectile is faster than the speed
at which that plate stops it:

```
W    = k(failure mode) · S · geometry · packing · (H_plate / H_core)
v_bl = √(2W / m_core)
```

`S` is the strength that resists this projectile, and which one that is depends on
how the barrier fails: a ductile metal shears, a ceramic crushes, a fiber panel
stretches (`σ_fibre · ε_fibre`). The geometry follows the same split — punching a
hole through a solid means shearing its perimeter through its own thickness, so
`π·d·T²`, while a fiber pack has no hole to punch and each layer takes its share
over the core's face, so `π·d²/4·T`. Only the fiber in a pack works, so a sewn
package is scaled by how much of it is fiber rather than air.

A ductile metal has two ways to give way, and **which one applies is a property
of the alloy, carried as data (`FailureMode`), never an outcome of arithmetic**:

```
ShearPlugging:  W = K_d · S_shear · π·d·T²        v_bl ∝ T
HoleExpansion:  W = K_h · σ_y · π·d²/4 · T        v_bl ∝ √T
```

What decides the mode is the alloy's **strain-hardening reserve**, read as UTS
over yield. Plugging is adiabatic shear: it needs the deformation to localise
into a band, and an alloy whose hardening is exhausted — quenched, aged,
cold-worked — lets it. RHA (1000/900 = 1.11), Ti-6Al-4V (1.08), AR500 (1.32) and
6082-T651 (1.12) all plug, and the 6082 obliquity trial confirms the plug law's
`sec θ` scaling to 1.5%. An alloy with reserve left hardens wherever a band
tries to start, so no band forms and the material flows aside instead:
structural mild steel at 450/250 = 1.8 is the corpus's one flowing metal. That
is also why 6 mm of mild steel stops "7.62 AP" nearly as well as 6 mm of RHA in
the papers (304.5 against 320 m/s): the flow path it forces on the core is the
expensive one, and no cost-based rule could ever say so — an earlier version of
this model chose the mechanism by `min()` over the two works, and the mild
ladder refuted it from its thinnest point.

The split pays twice. `K_h` is derived from the mild ladder alone (all seven
points, geometric mean; no hardness factor in the branch — flow resistance is
the plate's yield stress, already in the term) and `K_d` from the RHA ladder
alone, and the two calibrations cannot reach each other. Every mild point then
lands inside its own band, and the RHA-over-mild ratios come out at 0.90–0.99 of
the published ones with no shared constant behind them. `K_h = 6.6` also has a
physical address: cavity-expansion theory prices opening a hole at 3–5 times the
yield stress over its volume.

**What remains open, recorded rather than fitted away.** The per-row solutions
for `K_h` hold at 5.6–6.4 from 4.7 to 16 mm and rise to 8.4–9.0 at 20–25 mm:
past `T/d ≈ 2.6` the flow is *confined* — deep cavity expansion costs more than
thin-plate flow — and one constant cannot carry both regimes. That is the mild
shape test's recorded miss (a spread of 1.27 against the 1.15 a law is allowed),
deeper than any wearable plate, closable by a confinement term with data behind it.

Measured against the two ladders, model over published:

| `T/d` | 0.62 | 0.79 | 1.05 | 1.31 | 1.57 | 1.84 | 2.10 | 2.62 | 3.28 |
|---|---|---|---|---|---|---|---|---|---|
| plug (RHA) | | 0.98 | 0.98 | 1.01 | 1.01 | 1.01 | 1.01 | | |
| flow (mild) | 1.07 | 1.09 | | 1.07 | 1.05 | | 1.02 | **0.89** | **0.86** |

Two things follow, and the second bounds the first. The flow law drifts steadily
from +9% to −14% and breaks between 2.10 and 2.62, which is the confinement
above. But the plug law holds to 3.8% across its whole ladder — so a plate that
plugs is not affected by any of this, and no wearable steel or titanium plate is
in the flow regime at all. The open shape problem is real and it is not what
decides whether armour in this game stops a bullet.

**The hardness term is a decision before it is a curve: what happened to the
core.** One clamped power of the plate-over-core hardness ratio used to do every
job at once, and three vest passports refuted it with a sign pattern no ratio
curve can produce. The same titanium vest (6B3TM) was under-credited against the
mild PS core — its passport holds that round, and the model needed a factor above
1 at a ratio below 1, which a power of the ratio cannot say — and over-credited
against lead, whose SVD round the same passport sends through the chest. The 6B23
was under-credited against tungsten carbide: a factor of 0.41 demanded at a ratio
where the RHA ladder pins 0.32, so the term cannot even be monotone in the ratio.
Three fates, each with its own physics:

- **Rigid** — a quenched core (above `DeformCoreMaxHv`, ≈45 HRC) or any core the
  plate cannot stress to its yield. The contest is whether the plate's shear band
  or the core gives way first: `clamp((HV_p/HV_c)^1.96, 0.30, 2.08)`, exponent,
  floor, ceiling and the RHA-ladder derivation unchanged.
- **Deformed** — a softer core dies on the face when the contact stress reaches
  its own strength: Taylor's rigidity criterion in two-material form,
  `½ρ_plate·v² + q·Y_plate ≥ Y_core`, with `Y = 3.27·HV` (Tabor's constraint
  factor, pinned by 44S's published pair: 613 HV against 2000–2100 MPa yield) and
  `q = DeformPlateSupport` the plate's supported share. Velocity is in the
  criterion and the corpus shows it belongs there: the same construction-steel
  family is rigid at 335 m/s out of a PM and dead at 720 out of an AKM. A dead
  core loads the plate as spread mass over more than its own calibre:
  `clamp((HV_p/HV_c)^0.33, 1.05, 2.08)` — never below `DeformFloor`, growing
  shallowly, capped by the same ceiling the AR500 certificate pins.
- **Shattered** — a brittle core (above `BrittleCoreMinHv`; carbides and
  ceramics, no steel) cracks on a face hard enough, `HV_p/HV_c ≥ ShatterRatio`,
  and rubble is spread mass exactly as a mushroomed slug is: the dead-core factor
  covers both deaths. The 6B23 certificate is the anchor — 613 HV of 44S turning
  back the 7N24's 1300 HV VK-8 — and titanium at a ratio of 0.27 stays under it,
  which keeps the 7N24 the titanium-killer nothing in the corpus contradicts.

What the rework bought, on the evidence that demanded it: all three vest-passport
gates hold (the 6B23 stops the 7N24 it is certified against with no recorded
shortfall left; the 6B3TM holds the mild PS and is pierced by the SVD, both per
its passport), and nothing else in the corpus moved — the RHA ladder, the pistol
rungs, the AR500 anchor and every certified product read exactly as before.

**The fibre mode, and the two datasets that disagree about it.** Fibre used to be
the one failure mode with no published ladder at all — its constant came off two
certificates, and nothing measured whether the *law* was right. It has one now:
ten para-aramid points, two constructions of one Twaron fibre, shot to STANAG 2920
with the 1.10 g .22 FSP (Kośla et al., *Materials* 2022, 15(6), 2314). Each point
publishes an areal density as well as a thickness, so the packing fraction the
model needs is measured rather than assumed — the sewn packs come out at 0.48 fibre
by volume and the pressed laminate at 0.61.

What the ladder says:

- The woven ladder's **shape holds**: the model tracks it to a spread of 1.08
  across 3.6–10 mm, which is the first evidence that `π·d²/4·T` is the right form
  for a pack at all.
- The laminate ladder's shape **does not**: its error climbs from 1.09 at 2.2 mm to
  1.28 at 6.8 mm. Part of that may be packing rather than thickness — its last
  point is 17% denser than the rest of its own ladder, and per sheet it is the
  thickness that moved (0.23 mm against 0.27 everywhere else, the mass per sheet
  unchanged) — and a laminate ladder at constant packing would separate the two.
  Not all of it, though: the 5.7 mm point sits at the ladder's ordinary packing
  and misses as well.
- The constant it derives is **23.1 against the 28.8 the certificates demand**.
  That direction is the finding. A certificate is one-sided — the plate stopped the
  round, so the limit is *at least* the test velocity — so 28.8 is a floor, and a
  floor sitting above a two-sided measurement means the model is short of work
  somewhere. Moving `FibrousK` onto the ladder was tried: it puts a dozen certified
  plates below their own test velocity, which is not a recalibration but a model
  claiming real armour does not work.

So the constant stays where the certificates put it, the ladder rows carry the miss
in the open, and what closes it is a thickness law that fits both — thin fragments
and 21–33 mm bullet-rated plates — not a number chosen between them. Two of the ten
rows, the laminate at 5.7 and 6.8 mm, read 1.20 and 1.28 of the published limit
against a band of 0.15; the tests record those readings and hold the model to them,
so the miss can be closed but cannot quietly grow.

The other half of the same evidence is that fibre still reads the small fast bullet
and the big slow one in the wrong order (M193 against M80), about 1% the wrong way
on every polyethylene plate. The work goes as `d²·T` with no velocity in it, and for
these two rounds `d²/m` nearly cancels against the ratio of their test velocities,
so the model reads them almost level where the plates that pass M80 and fail M193
say the fast light bullet is the harder threat. That is about the area law and the
missing velocity dependence of fibre failure rather than the thickness law, and
this ladder cannot settle it because it is one projectile.

**Obliquity, measured.** The `1/cos θ` path length is not a small assumption: for a
plate that fails by plugging it says `v_bl` rises *exactly* as `sec θ`, that the
gain is the same for steel, aluminium and titanium alike (the material cancels),
and that a fibre pack gains only `√sec θ`. It was the last input in the armour model
with nothing published behind it, and it moves outcomes harder than any constant
here — a raid log had one vest reading `v_bl` from 767 to 1528 m/s on neighbouring
hits, all of it angle.

Two datasets now test it, both from the REL ballistic-limit database (Ryan et al.,
*Defence Technology* 2023; Mendeley `10.17632/4f92y6jzzh.2`, CC BY 4.0):

| angle | measured `v_bl`/`v_bl`(0°) | `sec θ` |
|---|---|---|
| 15° | 1.030 | 1.035 |
| 30° | 1.158 | 1.155 |
| 45° | 1.433 | 1.414 |

— 20 mm of 6082-T651 against the 7.62 APM2, all four angles in one trial
(Forrestal, Børvik, Warren & Chen, *Experimental Mechanics* 54: 471–481, 2014), and
the bare cores of the same bullets give 1.041 / 1.161 / 1.407. The secant law is
right to within 1.5% over the whole range.

The material-cancels claim gets its own test from twelve other pairs — ten
aluminium rows across seven alloys, plus one ultra-high-hardness steel at two
thicknesses, from four studies, each plate shot at 0° and 30°. They scatter from
1.06 to 1.16 about a
mean of 1.11, with the model's 1.155 at the top of that range: an angled plate in
the game is a few percent stronger than the average trial found. That is recorded
rather than fitted away, because one number falling out of the geometry is worth
more than an exponent fitted to the mean of twelve alloys nobody wears.

**Where it stops.** The published series ends at 45°. The cosine floor is 0.34,
about 70°, so everything between 45° and the floor is extrapolation on a law
verified over half that range, and nothing measures the fibre mode's `√sec θ` at
any angle at all.

### What mass the limit is computed against

The same trial settled a question the model had been answering wrong. Forrestal
fired complete APM2 bullets and, separately, their stripped 5.3 g cores into the
same plate: the limits came out within a few percent of each other — 501 against
514 at normal incidence, 718 against 723 at 45° — so half the bullet's mass makes
no difference to whether it gets through a metal plate. The jacket stays at the
face.

```
m_ductile = m_core + JacketCarry · (m_bullet − m_core),  JacketCarry = 0.05
m_brittle = m_fibrous = m_bullet
```

`JacketCarry` is `(514/501)² − 1` spread over the mass that is not core: five
percent. The split by failure mode is not a convenience — the trial is a **metal
plate**, and a tile does not get punched, it shatters and takes the whole
projectile with it, while a fibre pack catches what arrives. Reading those two at
the core's mass alone produces answers the standards themselves refute: a Level IV
tile stopping .30-06 AP more easily than M80 ball, and the ceramic class rungs
falling under their own certificates. What would extend the measurement: Forrestal's
experiment against a tile and against a pack.

The rule it replaced — *the whole bullet, always* — was defended on the grounds
that describing a 7N10 as its 1.7 g core made the round harder to stop than the
same round with no core described. That is still true, and it is no longer a
defence: the undescribed reading over-credits a bullet with mass its core never
delivers, and the measurement says so. Every mode constant was fitted against the
old rule and every one of them was derived again.

Below `v_bl` the plate holds. Above it, Recht–Ipson gives what carries on, and the
plug punched out of the plate leaves with it:

```
v_r = m/(m + m_plug) · √(v² − v_bl²)
```

The energy the armor took is no longer a constant to tune. It is `½m(v² − v_r²)`,
and it falls out of the limit.

### The class scale: game class = GOST class

An in-game protection class IS a GOST R 50744-95 class. The scale used to run one
rung high — the game's 2..6 stood for Бр1..Бр5, with class 1 an anti-fragment tier
below every standard — and the realignment removed the shift: the anti-fragment
tier is class 0, and each class above it is the Бр of the same number, anchored to
the specific energy of that class's own certification rounds.

| Class | GOST | Certification rounds (nominal test velocity) | Threshold, J/mm² |
|---|---|---|---|
| 0 | — | fragments and spent shot only; stops no pistol bullet | 2.5 |
| 1 | Бр1 | 9x18 Pst 57-N-181S at 335 m/s | 5.2 |
| 2 | Бр2 | 9x21 P 7N28 at 390 | 12 |
| 3 | Бр3 | 9x19 Pst 7N21 at 455 | 40 |
| 4 | Бр4 | 5.45x39 PP 7N10 at 895 AND 7.62x39 PS 57-N-231 at 720 | 65 |
| 5 | Бр5 | 7.62x54R PP 7N13 at 830 AND 7.62x54R B-32 at 810 | 90 |
| 6 | Бр6 | 12.7x108 B-32 at 810 | 165 |

Class 0 still has an armour component. EFT normally constructs `Repairable`, `Buff`
and `Armor` only when `armorClass > 0`; that would make the anti-fragment rung vanish
from the hit pipeline and leaves `ArmorPlate.Prefab` dereferencing a missing component
when an inspect window builds a helmet's locked panels. The always-on client bootstrap
creates the same three components for a durable class-0 template that names at least
one protected body or plate collider. EFT stores ordinary hats in the same equipment
template with dummy class, material and durability fields but empty protection arrays;
those remain componentless. The bootstrap does not relabel armour as Бр1, and
zero-durability equipment remains componentless.

Class 6 is deliberately empty: no man-portable armour holds a 12.7 AP round, so
nothing earns it — the rung exists to keep the ladder honest, not to be occupied.
Note what the identity costs: ammunition penetration stays anchored to vanilla
ratings (see Ammunition normalization), so the folk rule "pen ≥ 10·class beats the
plate" no longer holds — a Бр4 plate reads class 4 and stops the PS round whose
vanilla penetration is 35.

### The class an item carries is derived, not trusted

A class is a certificate a construction earned, and the game hands out ratings
without regard to the form that has to earn them: polycarbonate visors are stamped
class 4 and a development balaclava class 10, while some bare carriers are credited
with a ballistic package they do not have. Every armour item's label is therefore
derived, by three rules in descending order of trust — judged at the reference
constants, never at player tuning, or a config knob would relabel items:

1. **A published certificate outranks everything**, in both directions. The book
   carries it as `Rating`, already in Br terms: the Maska-1Sch is old GOST class 2
   = Бр2 whatever the game stamped on it, the Vulkan-5 really is Бр4, and the
   SSh-68 is rated for a 1 g fragment and nothing ballistic — class 0, whatever
   the model thinks 1.8 mm of steel holds.
2. **A documented construction earns its class** against the standard's own rounds
   (the `Certification` table in the book): the highest rung whose every
   certification cartridge the construction stops at test velocity, head-on,
   undamaged. The passport reading — V50 at the test velocity, not the strict
   zero-of-five margin — because the strict criterion solves rung thicknesses, and
   judging items by it would eat documented certificates through the model's
   recorded shortfalls. The earned class moves the label only DOWNWARD from the
   shifted vanilla label: a lift is a certificate's to make, never the model's,
   whose optimistic branches would otherwise hand 1.25 mm of titanium a rifle
   rating.
3. **Everything else carries the game's label shifted onto the Br scale**
   (vanilla − 1, floored at 0), held under the form's ceiling below.

The ceiling is a property of the form, not of the item, in Br terms:

| Form | aramid, UHMWPE | polycarbonate | metal, ceramic |
|---|---|---|---|
| sewn package | Бр2 | — | uncapped |
| pressed shell, visor, mask | Бр2 | Бр1 | uncapped |
| plate | uncapped | — | uncapped |

Both sewn fibre packages and resin-bonded fibre shells top out at Бр2. Their
constructions remain separate — loose plies are not pressed laminate — but Бр2 is
still a pistol tier; Бр3 introduces the hardened-core threat at which fibre alone
ceases to be the fielded answer. Past that a helmet gains a metal or ceramic element,
and a vest gains a plate, each a product in its own right. Metal and ceramic are not
capped — a heavier helmet really is a thicker shell — and neither is a plate, whose
thickness answers for it in the ballistic limit directly. The sewn aramid ladder is
3.0 mm below Бр1, 5.5 mm at Бр1, and the published 7.6 mm IOTV panel at Бр2; the
UHMWPE column follows the same density scaling at 2.7, 5.0, and 7.0 mm. The material
the ceiling reads is the book's,
not the game's: the construction is identified first, so a shell the game files
under Combined caps like the aramid it is actually made of.

The one exemption is a hard element the game files under some other slot, and it is
data rather than a rule: the Velocity SLAAP is 18 mm of polyethylene against the
7.3 mm of the thickest shell anyone fields — a rifle-rated applique that bolts onto
a helmet — so the reference book marks it a plate and its rating stands.

### The class threshold, for armor with no construction on file

Before that, a plate the book names neither as a product nor by class still gets a
construction from its own mass when it has one: the hard element is

```
t = m · f_hard / (ρ · A)
```

with `f_hard` and `ρ` the material's hard mass fraction and density from the book and
`A` the face of a standard plate size picked by the inventory footprint (152 × 152 mm,
203 × 152, 254 × 254, 254 × 318 — the grid is the only size the game carries). The card
weight is taken back to a mass first. Mods that ease carrying rescale every card in the
database, and a weight multiplier of 0.5 would thin every such plate by half; the
Makarov pistol's card (0.333 kg in the base game, without its magazine) stands as an
anchor, `s = card now / 0.333`, and `m = card / s` (`MassAnchor`). A missing or
weightless anchor says nothing and `s = 1`. This is the one place the model reads a
card weight.

An item the reference book cannot resolve — an invented plate, a mod's own — still
falls back to a specific energy against its class (`ClassULimit` is the table
above, indexed by the class itself, 0..6):

```
A_hit   = A · CoreAreaFrac · (1 + ExpansionOnArmor · X)
U_hit   = E / A_hit
U_limit = ClassULimit(class) · ULimitMult(material) · durability / max(cos θ, AngleMinCos)
```

Two things move the area the energy lands on, and they pull opposite ways.

The plate meets the hard core, not the calibre: a 5.5 mm tungsten-carbide core in a
7.85 mm bullet arrives at twice the energy density that the same energy spread over
the full jacket would. That is where armor piercing comes from, and it is read from
the round's published construction rather than from a multiplier keyed off how soft
the bullet is.

And a bullet that can deform flattens against the face of the panel before it has
finished loading it, so the same energy lands on more of the plate. This is why a
hollow point is poor against armor whatever energy it carries, and it is the reason
the two terms are separate: a soft bullet with a hard core — an M855A1 — does both.

Class thresholds are anchored to the GOST protection classes: each class is rated
against a specific test cartridge, so the threshold is that cartridge's specific
energy rather than an invented number.

An oblique hit presents more material along the path, hence the `1/cos θ` term,
floored so that extreme angles hand over to ricochet mechanics instead of
producing infinities.

Fibrous armor gets an extra reduction against sharp-nosed cores, which slip
between fibres rather than loading them:

```
U_limit ← U_limit · (1 − SharpVulnMult · clamp01((0.5 − X) · 2))
```

### The band

Real panels are not uniform, and a hard threshold produces a step nobody believes.
Penetration is probabilistic in a band around whichever limit applies — `v/v_bl`
where the construction is known, `U_hit/U_limit` where it is not:

```
P(pierce) = clamp01( (ratio − (1 − band)) / (2·band) )
```

Outside the band the outcome is deterministic.

### The price of the hole

A projectile that defeats the panel pays for it:

```
E_cost = E − ½m·v_r²                              a consequence, not a constant
v_out  = √(2·(E − E_cost) / m)                   the whole bullet decelerated as one
m_out  = m · CoreMassFrac · (1 − KFrag)          jacket stripped, then eroded
d_out  = d · √CoreAreaFrac                       what carries on is the core
X_base = clamp01((X − (1 − CoreMassFrac)) / CoreMassFrac)
X_out  = min(1, X_base · (1 + KDef))             flattening of what is left
```

What enters the body is slower, narrower and lighter, and the flesh model works
from that state. There is no separate "mitigation percentage" anywhere.

Three things follow from the core being what carries on. The hole is core-sized, so
it costs less to make. The jacket stops in that hole, and the energy it was still
carrying stays in the panel rather than disappearing. And the deformable material
goes with the jacket first, so a round that sheds one comes out **harder** than it
went in — an M855 that arrives as 0.65 g of steel penetrator is not a soft bullet
any more. `KDef` and `KFrag` are properties of the barrier: ceramic grinds a core
down and aramid does not.

### Local damage and wear

A worn plate is not uniformly thinner — it is intact where nothing hit it and
broken where something did. The old model multiplied the whole plate by a smooth
durability factor, which made a plate at 50% strength half a plate everywhere;
wear is now **probabilistic with one curve and two inputs**.

The curve: a spot carrying damage `x` (0..1) presents `1 − x^k` of its
thickness. `k` is how local the material keeps its damage — aramid at 4 loses
the cut fibres and nothing beside them, soft ductile metal and UHMWPE sit at 3,
hard steel and titanium at 2, ceramic at 1.5 because the crack web spreads and a
struck tile is rubble.

The inputs:

- **Seen damage.** Armor remembers where it has been hit; a new hit within
  `DAreaMm` of recorded ones is answered by geometry, nothing to roll:
  `x = 1 − (1−q)^n` over the `n` hits recorded there, `q` being the damage one
  hit does to a spot (ceramic 0.90, hard steel/titanium 0.50, soft
  ductile/UHMWPE 0.40, aramid 0.30). After one recorded hit a ceramic tile
  presents 15% of itself, hard steel 75%, UHMWPE 94%, aramid 99%.
- **Unseen damage.** The item entered the raid worn, or the hit memory (64
  records) overflowed. The chance of striking a damaged spot **is** the missing
  durability; a struck spot reads `x = max(missing, q)` — max, because a roll
  that said "you found damage" means at least one hit landed there, and with it
  the two paths meet at the boundary instead of telling two stories about one
  plate. A clean roll meets the full plate.

On a two-layer barrier `q` and `k` belong to the **layer**: one draw decides the
event, and the ceramic face answers it as ceramic while the fibre panel behind
answers as fibre — which is how a composite keeps stopping rifle rounds on a
cracked tile's backing, degraded but not gone.

The damage radius has an anchor the rest of the numbers lack: both certification
standards space their scored shots so that damage zones do not interact — NIJ
0101.06 demands 51 mm between hits — so no material's `DAreaMm` exceeds 51. The
`q` values are assumptions pending manufacturers' multi-hit data (which exists,
but for *spaced* hits, not one spot), and are marked as such in the config, on a
par with the certification criterion's `P_pass`.

Durability loss is driven by absorbed energy rather than by hit count —

```
Δdurability = E_absorbed / JPerDurability
```

— where a blocked hit absorbs the full energy and a penetration absorbs only
`E_cost`. But whether a hit is *allowed* to charge that price, and to record a
wear spot at all, is the material's decision (`ArmorDamageCalculator`), because
the multi-hit evidence splits three ways:

- **Ductile metal wears only past `WearDepthFraction` (0.5) of its thickness.**
  Partial-penetration depth follows from the failure law's own work integral —
  plugging work grows as `T²` so `p/T = v/v50`, hole-expansion flow grows as `T`
  so `p/T = (v/v50)²`. Below the fraction a stopped bullet leaves a dent and
  nothing else: no durability, no spot. Above it the price ramps linearly to the
  full energy price at the limit (a step would make `0.49·v50` free and
  `0.51·v50` full). The anchors: Armox 600T took repeated 7.62 M61 AP **on the
  same spot** without losing resistance — the craters do not deepen
  cumulatively, the dent floor work-hardens (Göde et al., *Eng. Sci. Tech.* 38,
  2023, `10.1016/j.jestch.2023.101337`) — and MIL-STD-662F reads a metal plate
  as pristine two projectile diameters from a crater, which is also what pins
  the metal `DAreaMm` at 15–20 mm.

  A projectile that **died on the face** (CoreFate other than rigid) reads its
  depth at `(v/v50)²` whatever the plate's own law: the linear reading belongs
  to a rigid punch boring its own calibre, and a mushroomed slug spreads over
  several calibres and shoves metal aside — the flow reading. This is the steel
  gong made honest: a magazine of soft-point 7.62x39 point-blank at 0.7 of the
  limit dents a Бр3 panel and costs it nothing, while ball arriving near the
  limit still pays most of the full price — which keeps the AR500 Level III
  certificate's six M80 a real test. Surfaced by a raid, not a paper: the first
  build of this rule read a lead slug's depth linearly and a Бр3 panel ate a
  magazine it should have shrugged off.
- **Fibre pays durability only for penetration.** Dyneema HB26 panels *gain*
  V50 during their own eight-shot test, and a hybrid soft pack shot at 75 mm
  spacing outperforms the same pack at 150 (van Es; van der Jagt-Deutekom &
  Broos, PASS 2024, `10.52202/080042-0031`). A blocked hit costs
  `FibreBlockWearFraction` (0) of the energy price — but still records its
  spot: the caught bullet has cut the fibres of its own channel, and the
  clearing evidence is spaced shots, not repeats into one crater.
- **Ceramic pays the full energy price both ways, unchanged.** The
  certification budgets land where that price already puts a ~45-durability
  plate — ~2 full-power rifle stops, ~3.4 intermediate, ~13 pistol — against
  ESAPI's three shots per threat (Rev G: three each of six threats), NIJ
  0101.06's one .30-06 AP for Level IV and six M80 for Level III, GOST's five
  shots at five-calibre spacing, and the observed 2–4 / 5–10 / 10–20 from
  destructive tests. Two hits into a ceramic/UHMWPE assembly leave a third of
  the one-hit residual strength, and a tiled face keeps double the residual of
  a monolithic one (Guo et al., *Materials* 15(3):901, 2022) — the tile-versus-
  monolith distinction is deliberately not modelled yet, one datapoint being
  too few to calibrate on.

An item the server has no geometry for (`v50 = 0`) pays the old full price —
there is no thickness to take half of.

## Behind-armor blunt trauma

F12 exposes **BABT model** in the regular Ballistics section: **Extended** is the
default mechanical model; **Simple** keeps the established stopped-round behavior.

A panel can transmit a blunt load whether it stops the projectile or is
perforated. The **Extended** branch consumes the existing armor decision's actual
incoming/outgoing projectile states. Successive armor contacts form one ordered
energy ledger; the final residual projectile continues into the wound model.
BABT does not subtract penetration work from it again.

```
E_deposited = E_in - E_out_primary - E_out_secondary
J_normal = p_in_normal - p_out_primary_normal - p_out_secondary_normal
```

An estimated reduced armor/body model separates the coherent motion excited by
that impulse from unresolved armor/projectile dissipation. Returned elastic
energy stays in the ledger, and energy retained in armor, damaged projectile
material or outgoing ejecta is not converted to trauma. Material/construction
inputs reuse the existing `Plates` and `Materials` data, extended with
mechanical properties and explicit engineering estimates.

**What the impulse moves.** The panel has two coordinates, and which two depends
on what it is made of. A **rigid construction** (metal, ceramic, bonded laminate)
translates as a whole and bends in one retained mode — the simply-supported
`sin(πx/a)·sin(πy/b)` with its mean `4/π²` subtracted, so that the mode carries
no momentum of its own and translation and bending are independent. Its
generalised mass is `μ = (1/4 − 16/π⁴)·M ≈ 0.086·M`; the impulse `J` gives the
translation `J/M` and the mode `φ'·J/μ` with `φ' = φ − 4/π²`, the shape value at
the hit less the mean (negative near an edge: the plate rocks). The seed is
`J²/(2M) + ½·μ·q̇²`, capped at what the **local zone** — the stack under the
bulge footprint `π·r²` of the impact spot, less the ejecta that left it, plus the
projectile retained in it — carried beyond the translation, `J²/(2·m_zone)`; the
remainder radiated into modes the reduction does not keep, and is written off as
unresolved armour dissipation, never body work. A **woven package** has no
bending stiffness: its local zone is a **cone** that carries the whole impulse at
`J/m_cone` and grows as it deepens, its base radius widening by `tan α` of the
pad spread angle per metre of depth and taking up fabric from the rest of the
panel. The fabric joins inelastically: it was moving with the rest, it leaves at
the cone's speed, so momentum is kept exactly and the kinetic energy the merge
costs — `½·m·Δm/(m+Δm)·(q̇_cone − q̇_rest)²` per increment — is the package's own
energy absorption, into the ledger. The cone's mass is state, not a function of
its depth: what it has taken up stays with it on the rebound. A projectile the
panel retained rides the cone at its apex — it is in the cone's mass and the
zone's, but it is not fabric, so it neither spreads with the base nor stands in
for fabric still to be taken up; the fabric grows from the first millimetre of
depth whatever the round weighs. The cone is restrained by the membrane's cubic
law and capped at a third of the panel's fabric (plus the rider) — the
generalised mass of the paraboloid membrane mode, at which the cone is the whole
panel's mode. A cone too light to carry the impulse within the
energy the projectile deposited is widened to the lightest one that does,
`m_c = J²/(2·E_dep)`; an impulse the whole panel cannot carry even translating
as one, `J²/(2M) > E_dep`, is an inconsistent reduction and is refused. The
earlier two-mass reduction paired the footprint's mass with the whole panel's
bending stiffness — a 100 kHz mode that does not exist, which both set the step
the solver could not afford and made the answer depend on the footprint knob.

**The impact spot.** The reduction keeps one flexural mode of the panel, the
simply-supported `sin(πx/a)·sin(πy/b)`, and excites it by a modal factor
`phi` — the value of that shape at the hit. The hit's position across the plate
collider's own box gives `phi = cos(πu/2)·cos(πv/2)` with `u, v` the in-plane
coordinates normalised to the box's half extents: one at the centre, zero on an
edge, where the impulse goes into translating the whole plate (which the carrier
straps take, not the body). The box is what the engine stopped the round with,
and twice the real plate's area (Hitbox anatomy); mapping the item's footprint
onto it is not done. The bulge moves along the plate's **normal**, not along the
projectile, so what is behind the spot is found by rays along the inward normal
from the centre and the rim of the bulge footprint: the share of them that meet
flesh is the coupling `κ` of the footprint to the body, and the flesh they meet
names the body region — a back plate hanging over the pelvis loads the abdomen,
and its lower edge below the pelvis loads nothing (`κ = 0`, no blunt injury, a
complete answer rather than a refusal). The footprint is the bulge on the
plate's rear, a few calibres wide (`BABT: bulge radius, calibres`), widened at
the pad's spread angle through everything between the plate and the body, and
the body-contact area is `κ` times it. The tangential component of the impulse
is not passed to the body.

**The panel behind the plate as the pad.** Any vest of class 3 and above carries
a trauma pad in reality; in the model the sewn-in panel (and nothing else, no
pad entity of its own) plays that part, by two mechanisms. As a woven layer of
the assembly it stretches under the bulge (the membrane law). As a thickness
between panel and body it **crushes**: the pad is an elastic / crush-plateau /
densification law over the contact footprint, in series with the body's own
skin, with the panel's own thickness, a through-thickness modulus, a plateau
stress and a densification strain per material (section 4 of the client config,
engineering estimates to be replaced by measured compression curves). The body
sees no more than the plateau force until the pad is crushed solid, after which
the skin alone carries the rest; the work spent crushing is the pad's own
dissipation in the closed ledger, counted once. A stack of panels is one
equivalent pad: thicknesses add, moduli combine in series, the weakest plateau
and the earliest densification govern. A carrier with its soft slot empty has no
pad and the panel presses on the skin directly.

**The body.** The loaded region is the lumped chain its impact corridors were
fitted with, and nothing else stands between the panel and it — in particular no
numerical penalty spring, whose stiffness used to set the force, the work and
the Viscous Criterion alike (a decade of it moved the force on a .408 stop by
fifty times and the body work by nine, and the model converged on nothing as it
stiffened). The chain is Lobdell's: the panel presses through the **skin**
(`k12`, 281 kN/m) on the **wall** (`m2`, the sternum and what moves with it,
0.45 kg), which loads the **torso** (`m3`, 27.2 kg, free to recoil) through a
visco-elastic stage — a spring (`k23`, 26.3 kN/m, doubling past 3.8 cm), a
damper with different values in compression and extension (`c23`, 525 and
919 N·s/m) and a Maxwell branch (`kve23` 13.2 kN/m in series with `cve23`
180 N·s/m). The **abdomen** is the same chain with its own parameters, reduced
from the AATD idealized abdominal corridors (Melvin et al. 1988, Schneider et
al. 1989): a 1 kg wall, the thorax skin, Trosseille's 12.9 kN/m stage stiffening
6.4-fold past 5 cm, and a 309 N·s/m damper — the plateau force of those
corridors over the impactor's speed, the same number at 4.3, 6.7 and 12 m/s. The
force on the body is the force through the skin, what a pendulum's load cell
reads; the body's deflection is the wall against the torso plus the skin's own
compression, what the pendulum's face measures against the spine. Every number
is a parameter of the reference book with its source, and the ladder test
(`BabtAnchorLadderTests`) drives each chain with the pendulum its corridors came
from — Kroell's 23.4 kg disc at 4.3 and 6.7 m/s, the 10 kg bar at 4.3, 6.7 and
12 m/s — and refuses any result that moves by more than a tenth when the solver
is told to step twice as finely. The profile is the 15 cm impactor's: a plate's
push over its whole face is read on that face, which the deliberately-not-modelled
list records.

**Two bodies: the body follows the width of the load.** The chain above is the
body behind a **plate**, which translates into the chest with its whole face —
the load the pendulum applied and the corridors were drawn for. A **woven
panel's cone** is a few centimetres wide, and it is nothing of the kind: its few
grams and the round they stopped, still at a hundred metres a second after a few
millimetres of cone, would meet a skin as stiff as the pendulum's whole face and
be read by criteria that measure a chest wall, so the Viscous Criterion read a
two-centimetre dent as a chest-wall velocity and every pistol round stopped by a
thin vest as a lethal blow. For a load that narrow there is one published
witness: the **clay of the backface-signature standard** (Roma Plastilina No. 1
as NIJ 0101.06 conditions it), the medium soft armour has been judged in since
the 1970s, chosen because its permanent deformation tracked the gelatin and
goat-thorax data the standard's limit was drawn from (Hanlon and Gillich 2012).
It is modelled as what it is, a rigid-plastic medium that charges its **yield
pressure per volume displaced**: the generalised force on the crater depth is
`p_y·dV/dq`, and for a cone whose base stays at the face while the apex deepens,
`V = π·q·r(q)²/3` with `r(q) = r₀ + q·tan α`, so a third of the base area at a
fixed radius, not the whole of it — the flanks sweep less clay than the apex.
The force acts while the cone deepens, is nothing while it retreats or until it
returns to the crater's bottom, and gives nothing back; the rest of the panel lies
on the witness's face and cannot enter, and whatever it carries into the face —
impulse and energy — is the witness's. The yield pressure is not a parameter but
a derivation from the standard's own calibration drop in the reference book
(`BabtWitness`: a 1 kg, 44.5 mm sphere from 2 m leaves 19 mm): the energy the
sphere arrived with over the spherical cap it displaced, about 1.1 MPa. **The
cone starts at the round**, not at a plate's bulge: its base is the round's own
radius, its mass the fabric under the round plus the round the panel kept, and
the fabric cannot outrun the round that pushes it — a cone the impulse would
drive faster than the round arrived is widened to the mass that carries it at
that speed. The 2.5-calibre bulge footprint stays a plate's: the rear-face bulge
of a rigid construction and the pad spread behind it. The spread angle is kept
at the configured 45°, which is also what the craters the standard produces
look like — 25–40 mm deep and 50–80 mm wide. The crater the cone leaves is the
**backface signature**; the panel's momentum the witness keeps is the ground's,
so the momentum ledger closes on the panel plus the impulse the witness took
(more than the round's when the panel bounces off on its membrane, as a ball
takes up to twice its own off a wall), and the energy ledger on the plastic
work done in it. The witness takes no pad: a cone is a soft panel's own, with
nothing between it and the body. The witness tests (`BabtWitnessTests`) close
the drop on itself, fire the standard's own 9 mm shot (8.0 g at 436 m/s) at a
panel of the class-2 vests' areal mass and require the signature inside the
standard — 34 mm as shipped — press the panels the raids stopped pistol rounds
on (9x19 at 435 m/s on 0.38 kg: 29 mm; .45 ACP AP at 293 m/s on 0.34 kg: 35 mm;
5.45 at 197 m/s on 0.15 kg: 17 mm), and refuse a signature that moves when the
solver is told to step twice as finely.

**Injury from deformation, not from energy.** What the body wall did decides the
harm. For the chest the solver reports the compression fraction (`C`, body
deflection over `BABT: chest depth, cm`) and the Viscous Criterion
(`VC = max(v·C)`, Lau and Viano), and the worse of the two against its AIS 4
anchor (`BABT: VC at AIS 4, m/s` 1.0, Viano and Lau's 25 % chance of AIS 4+;
`BABT: chest compression at AIS 4` 0.40, Kroell) gives an estimated AIS. For the
abdomen the three criteria Viano et al. (1989) correlated their lateral
abdominal injuries with, each at the value they read as a 25 % chance of AIS 4+:
the Viscous Criterion (`BABT: abdomen VC at AIS 4, m/s` 1.98), the compression
over `BABT: abdomen depth, cm` (`BABT: abdomen compression at AIS 4` 0.437) and
the peak force on the body (`BABT: abdomen force at AIS 4, kN` 6.73 — force was
the best correlate there), whichever says worse. The force is the force through
the skin, a quantity of the body chain; the earlier pressure anchor divided a
penalty spring's force by an impactor face and read every abdominal stop, a
9x18 included, as the cap. The abdomen here is what the hitboxes make it (Hitbox
anatomy): the two side boxes, the thin front plate over them, the pelvis and the
back skins over both. Blunt HP is `BABT: HP per AIS squared` times the AIS
squared — the same squares the organ zones are scored on (Organs), with 5.3
putting AIS 4 at a full chest — capped at `BABT: AIS cap`. Net work on the body
remains in the ledger as the energy control and is no longer the measure of harm.
For a penetrating hit the blunt HP is added once to the residual projectile's
wound at the health call, after vanilla absorbed-damage accounting; the existing
trauma, winded and blood effects read the AIS laid across their band.

**Injury from the backface signature.** Behind a woven panel the crater in the
witness is read the way the standard and the field read it. The recreation of
forty-seven field cases of behind-armour blunt trauma (30th International
Symposium on Ballistics, 2017) put the cases with no more than a bruise at a
mean depth of 29.2 mm and the cases with more at 43.6 mm — the 44 mm the
standard limits, where Prather's goat series put a few per cent of lethality
and no deaths (Hanlon and Gillich 2012). The estimated AIS is linear in the
depth: `BABT: witness BFS at AIS 1, mm` (29.2) reads as AIS 1, `BABT: witness BFS
at AIS 4, mm` (43.6) as AIS 4, nothing as nothing, capped at `BABT: AIS cap`, and
the HP follow the same AIS squares. A 9x19 stopped by a class-2 vest at 29 mm is
AIS 1, some 5 HP of bruise; the .45 AP at 35 mm AIS 2.2, 26 HP; where the chain
and its Viscous Criterion read all of them as the cap.

The **Simple** branch retains the previous Blunt Criterion approximation:

```
BC = ln( E_bfd / ( W^(1/3) · T_wall · D ) )
```

with `E_bfd = E_impact * BluntThroughput * energyScale`, `W` the configured body
mass, `T_wall` the configured chest wall thickness and `D` a fixed material spread
diameter, floored at the projectile caliber. `E_bfd` is an assumed transfer, not
measured rear-face deformation or calculated work on the body. These inputs do
not establish that a particular stopped round causes a particular injury.

The response is piecewise: below `BC1 = 1.8`, damage is a fixed `2 HP`; between
`BC1` and `BC2 = 3.4` it interpolates linearly to `40 HP`; above `BC2` it remains
`40 HP`. The internal-bleeding roll likewise rises linearly through the band,
not logistically. It is subject to the blood system's eligibility and
survivability gates. The severe branch adds a stamina penalty; it does not
calculate a distinct heart or lung lesion. This replaces vanilla blunt damage
when BABT is enabled and a shot context is available. **One response per hit:**
when the round went through more than one layer — a plate pierced, the panel
behind it stopping it — each layer is estimated from the energy it actually met
the round with, and the blunt HP applied is the mean of the layers, never a sum
and never twice.

An explicit reference solver with authored contact profiles remains separate from
the active transfer path. Unsupported geometry, body regions or inconsistent
physical budgets deliver zero blunt injury with a diagnostic, counted per raid;
there is no energy-based estimate in their place, and an unknown profile is not
silently represented as a measured product. Neither numerical
conservation tests nor successful integration establish real-product deflection
or clinical injury accuracy. Equations, provenance, runtime limitations and
validation are recorded in [BABT.md](BABT.md).

## Environment barriers

A wall, a door or a sheet of tin is a barrier with a material and a thickness, and
the same four values decide it as decide everything else. Vanilla decides it with
a gate instead: `PenetrationPower > collider.PenetrationLevel` and a coin flip
weighted by two per-material chances, after which a projectile that got through
pays **nothing** — the child spawned on the far side of a door carries the
parent's full speed, damage and penetration. That made the environment
transparent to the wound model (the same round is as lethal through a plank as in
the open) and left the obstacle gate as the last consumer of a template number the
rest of the mod had already replaced.

The engine hands over two facts about what was hit: a `MaterialType` and a
`PenetrationLevel` read **off the collider**, not off the preset — a map's
`_MedPen` and `_HiPen` variants are the same material with different numbers, and
a level designer may put any value on any object. The reference book
(`obstacle-reference.jsonc`, next to the plugin) turns that pair into a barrier by
naming a mechanism and the material's own published properties. It also carries a
thickness per level, interpolated piecewise-linearly between anchors and flat outside
them, but that is the fallback: where the collider can be measured, the scene wins
(see below). The level does nothing else: it used to be read as the designer saying
"this is a wall", overriding the material, and a raid census killed that reading —
level 100 carries concrete walls alongside an IBC tote's plastic cage, a polythene
box, a cistern, a boiler, a run of pipes and a patch of gravel floor. It is a blanket
"not meant to be shot through" applied by hand, and treating it as geometry made a
plastic tote bulletproof.

### Thickness, and what a collider means

How much of the barrier the projectile has to cross is **measured off the scene**, not
looked up. At the moment of the hit the engine hands over the collider that was struck;
a ray cast backwards from beyond it, tested against that collider alone, finds the far
face, and the distance from the entry point to it is the thickness along the actual line
of flight. Obliquity is therefore already in the number and the secant law above applies
only to what the measurement cannot see.

The measurement is taken as it comes. There is no sanity check against the book, and
that is the point rather than an oversight: a hollow shell measures as the whole shell
and an electric motor measures as an electric motor, which are exactly the objects a
per-material anchor gets wrong. The book's anchor is what a thing of that kind *usually*
is; the collider is the thing. An electric motor and a locker door are both `MetalThick`
and only one of them should stop a 5.45.

The anchors stay as the fallback, for the cases where the probe comes back with nothing:
a graze along the surface with no depth to cross, or a collider the ray cannot resolve.
The journal says which of the two produced the number, `h=2.03mm(measured)` against
`h=0.7mm(book)`, because when a wall behaves unexpectedly that is the first thing worth
knowing.

**A collider is not always a path.** Measuring it and believing the number made
barrels, plastic canisters and the corrugated sides of shipping containers
bulletproof, and rightly so on its own terms: a barrel is six hundred millimetres of
collider around one millimetre of steel, and the measurement reports the outline. What
separates the two cases is not in the geometry — Unity has no hollow flag, and
`MeshCollider.convex` is about physics representation rather than about the object.
What the game does carry is the `MaterialType` the level designer put on the collider,
and `MetalThin` on a barrel is that statement in as many words.

So the book classifies each material as solid through or a shell around air. For a
solid one the measurement is the path and is used. For a shell the measurement is only
the outline, and the wall is the book's thickness — which is what the anchor was always
describing. A shell is also charged **twice** where there was room inside it for two
walls with air between them: a bullet through a barrel really does cross steel going in
and coming out. How much room that has to be (`ShellCavityMm`, 150 mm) is the one
number here that is a judgement about how maps are authored rather than a piece of
physics, because a container panel is a single sheet whose collider is a few
centimetres thick and must not be charged as if it were a drum. It is the first thing
to reach for if sheet metal starts feeling expensive.

**What is measured against that threshold is the projectile's own path inside the
object, not the chord of the collider.** The distinction does not exist for a drum and
is everything for the commonest shape in the maps. A trailer, a gantry crane, a stack
of pipes, a truck body: each is one non-convex mesh drawn around the whole prop, and the
engine raises a collision at every face of every solid region inside it. The chord of
such a mesh is metres where its sheet is millimetres, so a chord-based rule read "there
is room for two walls in here" and charged the exit of each sheet as a second skin —
crossing two real sheets of one trailer cost up to four. What actually says whether
there was a cavity is how far the projectile FLEW inside the object since it last
struck it: two faces of one sheet are millimetres apart however big the mesh around them
is, and the two skins of a barrel are the barrel's diameter apart. That distance is read
off the projectile's own ancestry — every crossing spawns a child whose parent remembers
the collider it hit and where — so the nearest ancestor that hit this same collider is
the last time the chain was at one of its faces. Whether that ancestor met a front face
or a back one is deliberately not asked: a projectile crossing the second sheet of a
trailer meets its front face, and requiring otherwise would break the chain at exactly
the case this exists for.

Where there is no such ancestor to be had — a fragment born inside the object, a chain
the engine released early — the chord is still the best guess there is and the old rule
stands. The cost of the change is that a genuine cavity under 150 mm (a small pipe, a
box section) drops from two walls to one, which is an undercharge bounded by a single
wall of the book; if a crane leg should cost two skins, that is a question for its
material and not for the geometry.

There is one thing that rule cannot see, and it is the commonest object in the game
that has it: a door leaf. Geometry cannot tell a leaf from a single profiled sheet
lying inside a deep collider — but the scene can, because BSG park their door leaves
under a `DOORS` node, and the resolution layers below read it. Where they do not, a
name can say it instead (`DoorNames`, matched like the vehicle families over the
collider's own name and its ancestors'): Factory's entrance gate hangs off
`Enterance_Gate_01` with no such node in the chain at all, and on the maps that do
have one the gate's wicket door sits four levels below it, out of the ancestor walk's
reach. The same words carry the rest of the family — swing gates, the PTOR
checkpoint, garage gates, transfer gateways — which the census found on that same
plain-69 anchor. Roller shutters are deliberately left out of it and given a material
instead: a shutter is a curtain of 0.8–1.2 mm slats, one layer and not a leaf of two.
Either way the answer only says "this is a leaf"; **what a leaf is, the material
says** (`DoorLeaf` in the book), because nobody builds every door the same way:

- *Sheet that cannot carry itself* — thin steel, plastic — laminates: **a leaf is two
  skins over a frame** (`DoorLeaf: skins`), and its 46 mm collider is far under the
  cavity threshold, so without the rule it was charged one sheet where the bullet
  crosses two. The **entry** face is charged `DoorWalls` (2) of the book's wall and
  the exit face is left exactly as it was: under the cavity threshold it is free, so
  a leaf costs two sheets in total and no more.
- *A wooden door is ~50 mm of wood* (`DoorLeafMm: 50`) — a **fixed** thickness that
  replaces the shell's one-board anchor. Not the measured chord: a leaf's collider is
  the door assembly, 100–200 mm deep, and reading that as timber made every wooden
  door a safe. The collider's depth is the box's, not the wood's.
- *A thick-steel door is 5 mm* (`DoorLeafMm: 5`) and **one plate**, never two —
  nobody welds a door out of two slabs. Five is the armoured end of a real steel
  entrance door (1.5–3 mm of sheet over a frame); the plain-69 anchor it replaces
  was handing 1 716 ordinary colliders — entrance doors, interior metal doors,
  garage shutters, the PTOR gates — 10 mm of the heaviest steel in the game, the
  tier vanilla reserved for .50. A hull off a door still gets the anchor. The
  bunkers' blast doors and gates go the other way and are `Machinery` by identity
  outright — a hermetic door is a machine, and nothing a rifle carries opens one
  (the bunkers' interior shells wear the same material and stay in the
  building-shell class: they are not doors).

The count rides in the barrier itself, so everything that reads a thickness — the
ballistic limit, the path, the refusal gate, the journal line and the marker label —
argues about the same object. Vehicles are deliberately **not** given the flag: their
3 mm flank already contains the inner panel, and crossing the body is a chord over
the cavity threshold, which the ordinary shell rule prices at two flanks by itself.

Which materials are shells was settled empirically — first object by object off raid
journals, then by a survey campaign across four maps (one aggregated measurement line
per prop; 3 206 props under fire) checked against a census of all 18 430 collider
names in the shipped scenes. `MetalThin`, `Plastic`, `Fabric`, `Cardboard`,
`GarbagePaper` and `Glass` are sheets. `WoodThin` joins them because "thin" names a
board and what is built out of boards — cabinets, crates, pallets, doors, window frames
— is hollow; its colliders measured 50–96 mm where the board is twenty. `Rubber` joins
them because every object carrying it was a loader's wheel, whose collider spans the
whole tyre: read as solid it is unshootable, read as a shell the bullet pays for tread
going in and tread coming out, which is what a tyre is. `MetalThick` joined with the
campaign: its census carriers are barrels, cisterns, pipes, gates, trucks and
dumpsters — outlines around air that measured as metres of "steel" — and the genuinely
dense ~2.6% (machinery, rails, columns, hatches) is carved out by name instead (see
the reference below). `WoodThick` stays solid on the opposite evidence — logs, piles,
stumps and live trees measure honestly, and a closed crate reads as a box full of
something rather than as a bare plank.

One consequence worth stating. Map geometry is not authored to be shot through, so what
the model reads is whatever the level designer drew — a door whose collider is twice the
door, a housing that is solid where it looks hollow — and the mod now inherits those
decisions instead of averaging over them.

### The path through it

```
h_path = h / max(|cos θ|, AngleMinCos)
```

The same secant law and the same clamp as the armor model, for the same reason: a
graze presents more material, and without a floor it presents infinitely more.

### Steel

A steel sheet is the armor model's problem with a different plate. It goes through
`BallisticLimit` unchanged — ballistic limit, Recht-Ipson residual, plug mass and
all — against structural mild steel: 250 MPa yield, 158 HV, 7.85 g/cm³, failing by
hole expansion rather than by shear plugging, because an alloy with
strain-hardening reserve left cannot localise a shear band at any price. Those are
the same figures the published mild-steel ladder in `ArmorStandardTests` is
measured on, so the environment's sheet metal and the armor model's one non-armor
alloy are literally the same material.

The thicknesses are what the objects plausibly are: 1.0 mm for the common sheet of
the environment (`MetalThin` — the survey census put 95% of its instances on one
level, and the typical carrier is a car body or a cabinet at 0.8–1.0 mm, not the
0.5–0.7 fence profile the first edition was anchored to), 1.5 mm for scrap lying over
itself (`GarbageMetal`, 7), 3 mm for a vehicle's flank (`VehicleChassis` — an outer
panel of 0.8–1.0, an inner panel of 0.7–1.0 and the window mechanism, intrusion beam or
seat frame between them; a shell, so crossing a whole car pays both flanks), and
a 2 / 4 / 6 / 10 mm ladder for `MetalThick` at its four levels (7, 18, 32, 69).
That ladder reproduces vanilla's hierarchy for a pistol round by geometry rather
than by a threshold — 9x19 ball crosses 2 mm and 4 mm and stops at 6 — and lets a
rifle round through all of it, which is what a rifle round does to mild steel.

The vehicle flank is anchored the same way, on what shooting cars is known to do: its
limit for 9x19 ball comes out at 281 m/s, so across a pistol's useful range the near
door is roughly even odds, what gets through arrives nearly spent, and the far flank
stops it outright — while rifle ball crosses the whole car with two thirds of its
speed and a slow heavy pistol round (.45 ACP ball) does not cross even one side.

The limit itself is a distribution, not a number. The certification criteria the
armor model is calibrated against price the shot-to-shot scatter of a measured V50
at a coefficient of variation of 0.04, and each encounter with a sheet draws its
own limit uniformly within the ±2σ of that — one draw per encounter, shared by the
verdict, the residual and the ricochet gate, because all three describe the same
square inch of material. Near the limit this makes what the testing standards call
a zone of mixed results: some rounds dribble through and some stop, instead of
every round splitting the same way at a single figure.

### Bulk media

Everything with substance — wood, cardboard, rubber, gravel, snow — obeys one law,
parameterised by the material's own crushing strength and density. A projectile in
a resisting medium meets a static term (the material's strength) and an inertial
term (throwing the material aside), which is Poncelet:

```
F = A · (S·σ + ½·C_d·ρ·v²)
```

Integrating it gives the depth and the residual directly:

```
λ      = 1000 · (m/A) / (C_d · ρ) · (1 − ExpansionDepthFactor · X)     mm
v_stop = √( 2000 · S · σ / (C_d · ρ) )                                 m/s
D      = λ · ln( 1 + (v/v_stop)² )                                     mm
v_res  = v_stop · √( max(0, (1 + (v/v_stop)²)·exp(−h_path/λ) − 1) )    m/s
```

with `σ` in MPa and `ρ` in g/cm³. It gets through when `v_res > 0`, which is the
same statement as `D > h_path`.

This is the wound channel's law with the static term kept instead of dropped.
Gelatin has almost no strength, so there the term vanishes and the depth collapses
to the familiar `λ·2·ln(v/v_stop)`; wood has a great deal of it, and dropping it
puts a rifle round and a pistol round a factor of two apart in pine when the
published tables put them a factor of four apart. The consistency check runs the
other way too: read the wound channel's fitted 50 m/s backwards through the
`v_stop` expression at ρ = 1.0 and it asks for a strength of 0.25 MPa, which is
where 10% ordnance gelatin's quasi-static crush strength actually sits.

One difference in reading. Here `D` is where the projectile comes to **rest**,
because the medium's static term brings it to rest. The wound channel's `L` is
where tissue stops being **cut**, which happens long before the bullet stops. The
two are not the same quantity and must not be compared as if they were.

**The two constants come from theory, not from a fit.** `S` is the confinement
factor cavity-expansion theory puts at three to five times a material's uniaxial
strength — the same scale the armor model's ductile hole-growth constant sits on —
and is taken at 5. `C_d` is Poncelet's inertial coefficient, taken at 1, the
classic value for a blunt cavity. What justifies them is that with pine's own
published properties (6 MPa across the grain, 0.50 g/cm³) four cartridges spanning
a factor of six in energy land where Hatcher's white-pine tables put them:

| Cartridge | m, d, v | Model | Published |
|---|---|---|---|
| .22 LR | 2.6 g, 5.7 mm, 330 m/s | 132 mm | ~4-6 in |
| .45 ACP ball | 14.9 g, 11.5 mm, 250 m/s | 120 mm | ~5-6 in |
| 9x19 ball | 8.0 g, 9.0 mm, 380 m/s | 199 mm | ~6-8 in |
| .30-06 M2 ball | 9.7 g, 7.82 mm, 838 m/s | 778 mm | ~27-30 in |

Pine's stop velocity comes out at 346 m/s, which is why a pistol bullet spends most
of its path in wood pushing through it and a rifle bullet spends most of its path
throwing it aside.

Everything else with bulk carries its own two properties on the same law:
corrugated board at 0.3 MPa and 0.10 g/cm³, cloth at 0.05 and 0.15, rigid sheet
plastic at 45 and 1.20, rubber at 15 and 1.20, fired clay tile at 40 and 1.90,
loose aggregate at 1 and 1.60, compacted snow at 0.3 and 0.35. The thicknesses sit
beside them in the book.

### Packed media: a carrier and its contents

One material is not enough for palletised cargo, and averaging two into one gets
both ends wrong at the same time.

A pallet of boxes is two things at once. The **stack** is cardboard around air: clip
a corner of it and it has to cost about what a cardboard box costs. What is **in**
the boxes is packed goods, and a round sent down the long axis of a loaded pallet
meets a great deal of it. The book used to answer both with `GenericSoft`, one
homogeneous solid at 0.40 g/cm³ over the whole measured chord. That made a corner
clip stop rifle fire, made the long axis no worse than the short one — the chord is
the only thing a homogeneous medium reads, and it does not know how much of the
object is behind it — and made every shot into the same pallet come out identical,
which is the one thing shooting into stacked cargo demonstrably is not.

So the carrier is crossed **continuously** and the contents are met **discretely**:

```
layers  = ceil(h_path / SpacingMm)
step_i  = min(SpacingMm, remaining)                 mm of carrier
package = ContentFraction · step_i  with probability Chance    mm of contents
```

Each sub-crossing is the ordinary bulk-media law above; the projectile's whole state
— speed, mass, calibre, deformable fraction and **yaw** — is handed forward from one
to the next, so a package met late in the stack is paid for at the yaw the earlier
ones left. Deflections do not add: each layer throws the round off in its own
direction, so they combine in quadrature, as a random walk does. `Penetrates` means
it survived every sub-crossing.

Two properties fall out of this that a homogeneous medium cannot have. The first is
that the cost grows with the path **in packages** rather than in millimetres, which
is the difference between a corner and a long axis. The second is that it is a
**lottery**: two rounds on the same line get different answers, one threading the
voids and one meeting three boxes of goods.

The shipped numbers: the carrier `BoxCargo` at 0.1 MPa and 0.03 g/cm³ (corrugated
board at the volume fraction a stack of boxes actually has, i.e. near enough to air)
and the contents `BoxContent` at 1 MPa and 0.40 g/cm³ — the density the whole pallet
used to be given, now carried by the fraction of it that earns it. Spacing 300 mm,
`ContentFraction` 0.3, `Chance` 0.5.

**The spacing is a grain size, not a strength knob.** A package is a *fraction of
the layer it sits in*, so the expected cargo per metre of path is
`ContentFraction · Chance` — 15% — whatever the spacing is. It is not perfectly
neutral, and the reason is worth stating because it was the first thing the model
got wrong: **once yaw exists, slicing a homogeneous medium is no longer free.** Each
slice asks the destabilisation question again, and the sum of `Work` over slices
always exceeds the `Work` of one crossing, so a finer stack is a slightly stronger
one. Measured over 4 000 seeds, a 5.45 BS across a 1200 mm pallet (mean exit
velocity, a stop counting as zero):

| Spacing | 600 | 300 | 150 | 100 |
|---|---|---|---|---|
| Mean exit, m/s | 405 | 325 | 281 | 265 |

It converges, and halving the shipped spacing costs 13% of the answer. That is the
honest residue of the mechanism; it is pinned as a band under a fifth rather than
claimed to be nothing, and it is why the spacing is a weak lever rather than a free
parameter.

**Measured behaviour.** 5.45 BS (3.68 g, 5.6 mm, 850 m/s) and 9x19 ball (8.0 g,
9.0 mm, 380 m/s), rigid, square on, exit velocity by how many packages the draw
actually produced:

| Packages in 1200 mm | 0 | 1 | 2 (expected) | 3 | 4 |
|---|---|---|---|---|---|
| 5.45 BS out, m/s | 704 | 510 | **301** | 149 | stopped |
| 9x19 out, m/s | 312 | 248 | **178** | 96 | stopped |

and the three geometries over 4 000 seeds each:

| Geometry | Through | Mean exit (5.45) |
|---|---|---|
| Corner clip, 300 mm | 100% | 763 m/s (702-824) |
| Across a pallet, 1200 mm | 94% | 347 m/s (149-704) |
| Down the length, 2400 mm | 15% | 171 m/s |

A corner is a cardboard box, a crossing is survivable and expensive, and the long
axis usually is not survivable — with a real chance of the round threading it,
which is the point.

Two things are deliberately left out and are listed again under *What is
deliberately not modelled*: the layers are **isotropic along the path** (a real
pallet is layered and knows where its top is, and a shot along its layers meets
different geometry from one across them), and an IBC tote is assumed empty rather
than remembering whether the first round found liquid in it.

### Concrete, brick, and the free rear face

Concrete obeys the same law, with two things said about it that the softer media do
not need.

**The strength is not the cube strength.** A projectile opening a cavity in concrete
meets far more than the unconfined compressive strength `f'c`, and how much more is
itself a function of `f'c`. Forrestal's cavity-expansion fit, validated against
penetration data at 14, 35 and 97 MPa for striking velocities from 250 to 800 m/s,
puts the resistance at

```
R = S · f'c        with        S = 82.6 · f'c^(−0.544)      (f'c in MPa)
```

so ordinary structural concrete at `f'c` = 30 MPa resists at 389 MPa. That is the
same product `S·σ` the Poncelet law above already asks for, so nothing new enters the
model: the book carries `R` divided by the global confinement factor of 5 and the
depth law multiplies them back together. The check is a published test the fit was
not made against — 120 mm of ultra-high-performance concrete takes 55 mm from a
7.62 ball, and the same law at that material's strength says 57.

**A slab is not a block.** The depth law answers for a semi-infinite medium. A wall
has a free rear face, the compression wave reaches it and throws a cone of material
off it, and the projectile follows through the gap without ever having to cross that
last part. The NDRC relation puts the perforation limit for concrete at about 1.3
times the semi-infinite penetration, so the model divides the path by a per-material
`SpallFactor` before comparing:

```
h_resist = h_path / SpallFactor
```

This is a property of brittle failure, not a fudge for concrete: steel petals, wood
splits, and both are left at 1. What it changes is exactly the case it should — a
wall between one and 1.3 depths thick is perforated with very little left, which is
what shooting through masonry looks like.

**One preset, two materials — split by name.** The game puts `Concrete` on brick walls
as well, and fired clay brick is the weaker and lighter of the two: 15-25 MPa against
concrete's 30, 1.9 g/cm³ against 2.35, and fired clay's hardness rather than crushed
stone's. What separates them in the scene is that the level author said so in the
object's name — `Area_01_inside_wall_C_bricks_01_BALLISTIC_concrete` — so the book
carries a `Brick` material of its own and a name rule that selects it.

The strength follows the same route as concrete's: `R = S·f'c` at `f'c` = 20 MPa gives
324 MPa. Applying a fit made on concrete to brick is an extrapolation and is named as
one here; what it is not is a free parameter.

What comes out of it, at one course of 115 mm: a pistol round is stopped by both, a
hard-cored 5.45 crosses brick and not concrete, a 7.62 crosses both, and a .50 crosses
two courses of brick. A structural concrete wall at 300 mm stops everything.

### Resolution layers

The brick rule was the first admission that **the `MaterialType` is not the last word on
what a collider is made of**, and the census settled how far that goes. Of 567 504
colliders in the shipped scenes, 346 080 carry a `_BALLISTIC_<word>` suffix — the level
designer's own word for the material — and about six thousand of those words contradict
the material on the same object. Whole classes were affected and no hand-written rule
had reached them: 1 099 `WoodThin` colliders whose name says metal (door frames, sling
loops, the capped lids of equipment boxes), 454 `MetalThin` whose name says concrete (an
entire shower block), the Labs holding cells tagged as sheet while their `Chainfence`
material gives them away for free, 209 colliders of `MetalNoDecal`, a preset with no
rules of its own at all. Ten thousand more colliders hang under the scene's own
`VEHICLE(S)` nodes, where a sheet is a car's flank rather than a road sign.

So a material is resolved in **three layers**, in this order, and each of them can only
ever *add* a material the book already defines:

```
identity (NameOverrides)  →  suffix  →  taxonomy  →  the preset
```

- **Identity** — the book's own name rules, below. It settles the question outright:
  an object claimed by name is that object, and no later layer may take it back. That
  finality is not a convenience, it is what protects the exceptions — armour parked
  under a `VEHICLES` node is still armour, a shipping container on a truck bed is still
  a container, a loader's counterweight whose own name says `metalthic` is still cast
  iron. Names are tried in order, the collider's own first and then its ancestors,
  nearest first, three transforms up, because half the scene names its colliders
  nothing at all: a BTR is three boxes called `MetalThick` under `balistic/BTR_82`, a
  fridge door is `Fridge (1)/Door_D/Ballistic 1/Metal 1`. A named part settles the
  question itself and never consults its parents.
- **Suffix** — the word after `_BALLISTIC_` in the collider's **own** name, through the
  book's `SuffixAliases`. Only the collider's own name: an ancestor may say what the
  prop *is*, but not what this particular box is made of, or the panel and the frame of
  a metal-framed wooden door would be priced alike. The word is normalised (the density
  flags `_LowPen`/`_MedPen`/`_HiPen`, a baked-in `_PL100` and trailing numbering are not
  material) and looked up whole first, then with up to two trailing segments dropped, so
  `metalthin_top` finds the sheet while `wood_thin` resolves as itself long before it
  could decay into the ambiguous `wood`. BSG's misspellings are in the table on purpose
  — they are in shipped scenes, and it is the engine's own suffix parser failing on them
  that dumps their colliders onto `None`. The ambiguous half of the vocabulary is
  deliberately absent: bare `metal` and bare `wood` sit on thin and thick carriers
  alike, so they name nothing.
- **Taxonomy** — what the scene graph says the collider is part of, applied to whatever
  the layer above left, which is a deliberate chaining: a `WoodThin` collider whose own
  name says `metalthin`, parked under `VEHICLES`, is read as sheet and then as vehicle
  skin. Grouping nodes are matched as **whole ancestor names**, never as substrings —
  `vehicle` as a substring swallows the `vechicle_BMP2` prop and everything parked in a
  named car park, `door` would catch a fridge's `Door_D`. Nodes alone are not enough
  either: 5 101 vehicle-named colliders live outside any `VEHICLES` node, the same
  Chevrolet Cruze sitting under the node on one map and under `OFF` on another, so the
  book also carries a census-built list of model words matched anywhere in the
  collider's line. The tempting short ones were refused: bare `man_` catches `woman_`,
  bare `paz_` catches props that are not the bus. `MetalThin` under a vehicle becomes
  `VehicleChassis`, `MetalThick` becomes structural plate; a `DOORS` node changes no
  material at all and instead marks the collider as a leaf, whose construction the
  material's own `DoorLeaf` word decides — skins, solid, or one plate, as described
  above.

The failure mode of every layer is the same and it is the old answer: an object whose
name says nothing keeps the preset, a map or a mod that names things differently keeps
the preset, a word the tables do not know keeps the preset, and a rule pointing at a
material the book does not define keeps the preset. A suffix also loses outright to the
substances in `SuffixFinal` — concrete, stone, ground, water, a body — where the word
describes the skin and the material is what the projectile has to cross: 297 `Concrete`
colliders say `tile` and 55 say `stone`, and a tiled wall is still a wall.

**The name-override reference.** What began as the one brick rule grew, with the survey
campaign, into the book's reference of name rules — every keyword validated against the
full census of collider names, and the words that looked obvious but caught the wrong
things (`rail` catches handrails, `transformer` the substation shed, `engine` a fire
engine, `motor` a motorbike, `table` the Warehouse*Vege*table) recorded as rejected.
Fifteen of those rules are gone again with the layers, because the suffix reproduces
them for every material at once (the `metalthin` rescue on thick metal, `chainfence` on
plastic, `woodthin` on thick wood, and most of the `None` typo block). What is left is
what a layer cannot do: words that are not suffixes at all, shields that must beat the
suffix, and dead branches kept as insurance for maps nobody has surveyed. The families:

- *Steel*: `gunsafe` → a 4 mm steel box; `chainfence` → the free-pass mesh the
  designer's own suffix names, kept as an identity rule purely for the ordering (the
  suffix layer would say the same thing, but `metal_stairs` below is identity and
  would claim the mesh treads of stairs 02/07/08 before the layer ever ran);
  `container` → 1.6 mm corrugated Corten; stairs and
  loader chassis → structural plate (8 mm — the 6–10 mm class between a car body and
  armour). On `MetalThick`, the dense carve-outs → `Machinery` (solid, measured):
  pump machinery, turbines, transformers, switchgear, generators, robot arms,
  columns, rail track, ATMs, cast hatches, a turret, loader counterweights (cast
  iron, confirmed by eye in a raid), heavy plant (an excavator, a Kirovets), and
  the armoured fleet — BTR, BMP-2, T-90 (both spellings: the drivable one calls
  itself T_90A and slipped the first rule), Tigr, Typhoon, Stryker; a BTR hull had
  carried its material at a level the ladder read as 2 mm, and a 9x19 crossed it
  in a raid, and the BMP's turret sat on the plain anchor until an AK crossed it. Steel drums go the other way — 1.2-1.5 mm of sheet, not plate.
  Soft-skinned trucks and appliances go the other way: a fridge is sheet, not the
  10 mm the plain-69 anchor hands every shell, and every Kamaz variant's cab doors
  are `VehicleChassis` — a truck cab door is built like a car's, two panels with the
  window mechanism between them — while the chassis rails, body and drum stay plate.
  (The `metalthin` rescue on the thick material, ~1100 colliders and the largest
  single rule the book ever had, is now the suffix layer's work and no longer a rule
  at all.) The Terrakot mall's steel-clad exterior faces go to Concrete — read
  as a 10 mm shell they made a shoot-through building. Heavy plant (a JCB backhoe,
  an asphalt paver, a road roller) is structural plate — not Machinery, because one
  collider spans the whole machine, cab included; the roller's thin-tagged cab stays
  sheet like a Kamaz door. Cast-iron heating radiators go to the GunSafe shell: ~4 mm
  of iron plus a water column is exactly what that 4 mm shell prices, while the bare
  word `radiator` was refused — the Heating_Radiator_Set parent hangs over a family
  of pipes the ancestor climb would have turned into safes. A shower block's lockers
  (`case_shower`) name sheet back at themselves, the same kind of shield as the ammo
  crate below: BSG tagged the whole block `concrete`, which is 454 of the census's
  sheet colliders saying it, and left to the suffix layer a changing-room locker is
  read as a concrete slab.
- *Wood*: crates that are boards around air → the board shell; firewood billets
  (`poleno`) the other way, boards → solid timber; a closed ammunition crate names
  its own material back at itself (`ammobox` → `WoodThick`), which is a shield rather
  than a change — the crate's name says `metalthick` and the suffix layer would
  otherwise turn a box full of shells into a shell full of air.
- *Cloth that only wears cloth*: sandbags and rubble sacks → `Sand`; mattresses and
  upholstered furniture → `Upholstery` (low-density bulk: a pistol round dies inside a
  couch, a rifle round crosses it slowed).
- *Containers that are their contents*: palletised cargo (`polythene_box`,
  `box_carton`, `pallet_cardboard`, `pallet_weapon_box`) → `BoxCargo`, a carrier with
  packages drawn along the path rather than either empty boxes or one averaged solid
  (see "Packed media: a carrier and its contents"); cable drums → `Cable` (wound
  copper — a rifle ball dies inside a full drum); the construction-debris dumpster →
  its fill, so only its corners, where the chord is short, give.
- *Props stranded on ground materials*: sandbag walls on `Soil` → `Sand`; curbs on
  `Stone` → concrete, stone planters and garden fences → masonry; a crushed-concrete
  barricade on `Gravel` → concrete. The ground materials themselves stay impassable —
  broad words like `rock` were rejected exactly because they reach terrain cliffs.
- *Masonry by eye*: Factory's `inside_wall` family is visibly brick under the
  plaster and joins the `_bricks_` names on the `Brick` material.
- *Glass*: `glass_block` → a hollow block, ~10 mm of glass per face; `armored_glass` →
  a BR4-class laminate that stops handguns and not rifles; debris (`chunk`, `broken`)
  is claimed by identity rules first and stays plain glass.
- *The `None` bucket*: the census showed it is mostly BSG's own typos — `metaltin`,
  `chainfance`, `fabrick`, `concete` fail the engine's suffix parse and land lamp
  posts and a wood stove on "impenetrable". The misspellings themselves now live in
  the suffix table, where every material benefits from them; what stays here as rules
  is what the layer cannot see — words that are not suffixes at all (`post`, `rubble`,
  `metall`, and the `concrete` whose carriers say it in the middle of the name) and
  the shields that must beat the suffix (the loader counterweight's own name says
  `metalthic` and it is cast iron). The true default collider matches none of it and
  stays impassable.

Order within one material's rules is meaningful — first match wins — and two
collisions are deliberate: `gunsafe` precedes `container` (a safe's name contains
both), debris identity rules precede `glass_block`.

### Through for a price, and walls

Glass is neither mechanism: a pane is fractured out rather than crushed through, so
what it costs hardly depends on what is doing it. It carries a flat energy price
instead (15 J for a pane, 8 for one already shattered), paid out of the
projectile's energy and scaled by the same secant. A 9x19 loses 5 m/s crossing a
window; a birdshot pellet loses most of what it had, and one that has slowed to
200 m/s does not get through at all. Wire mesh and low grass are the same mechanism
at zero cost.

Stone, asphalt, soil and gravel are walls, and stay walls for a reason the measurement
cannot fix: ground and road surfaces have no far face for the probe to find, so there
is no thickness to compare a depth against. Concrete used to be in that list and is not
any more — a concrete wall has two faces, and once the near one is struck the far one
is measurable like any other object's.

`PenetrationLevel` no longer overrides anything. It was read as the designer saying
"this is a wall" whenever it reached 100, and a census of one raid's journal retired
that reading: the colliders carrying 100 are concrete walls and floors, and also an IBC
tote's plastic cage, a polythene box, a water cistern, a boiler, a reactor housing, a
run of pipes, thin metal on a pillar, and a patch of gravel floor. It is a blanket "not
meant to be shot through" applied by hand, not a statement about geometry, and reading
it as one made a plastic tote bulletproof. The level now does one job: selecting a
thickness from the book's anchors, for the cases where the scene cannot be measured.

### How hard the barrier worked

One quantity ties the rest of this section together:

```
Work = 1 − v_res / v
```

the share of its speed the barrier took. A plate is always a serious barrier, so the
armor model can apply its constants flat; an obstacle ranges from a sheet of paper to a
log, and the difference between a bullet that lost a tenth of its speed and one that
lost half is the whole difference between a scratch and a mushroom. Everything a
barrier does to a projectile beyond slowing it is scaled by `Work`, which is why one
set of constants covers the whole table.

### Yaw, and why the second wall costs more than the first

Everything above prices one crossing. A row of them was priced wrong, and obviously so:
a rigid core crossed a line of oil drums in a straight line, losing the same six percent
of its speed at the fifth wall as at the first, because nothing in the model made the
projectile any different on the far side. Deformation is scaled by `Work`, and `Work` on
a millimetre of sheet is a few percent — so the bullet came out of the first barrel
virgin, and out of the fifth virgin as well.

Deflection is not the missing piece and must not be stretched into it. It is pinned on a
measured anchor (a 9x19 two degrees off through a pine door) and on 1 mm of steel it
honestly gives about half a degree; a row of barrels is not stopped by a bullet
wandering. What stops it is that the bullet **arrives at the next wall sideways**. A
projectile leaving a barrier is turning, and a turning projectile presents several times
its own frontal area to whatever it meets next — so it drags more, digs less deep, needs
a much higher ballistic limit and is thrown further off line, all at once.

**The state.** One number per projectile, `yaw ∈ [0,1]`: 0 nose-on, 1 fully broadside. It
is durable and it is inherited — recorded against the projectile object and found again
by walking up the chain of parents, exactly as the deformable fraction is (see the end of
"What the barrier leaves of the bullet"). A bullet through a wall spawns a child on the
far side, that child spawns another through the next wall, and each finds the nearest
ancestor a barrier had its way with.

**What a crossing adds:**

```
Δyaw = YawGainK · Work · (L/d − 1) · (1 + YawObliquityK · tan θ)
yaw' = min(1, yaw + Δyaw)
```

Three factors, none of them new to the model:

- **`Work`** — the share of the speed this barrier took. The same measure of "how hard
  did this barrier have to work" that scales the core's deformation, and it is what keeps
  a sheet of tin from doing what ten millimetres of plate does without a second table of
  constants.
- **`L/d − 1`, slenderness** — the lever arm. A long thin projectile has a large
  overturning moment about its own centre and very little polar inertia to resist it; a
  sphere has neither. `L` is the same length the broadside geometry uses — published per
  cartridge where a measurement exists, inferred from mass and calibre otherwise (see
  [Bullet length](#bullet-length)) — so the two halves of the mod agree about how long a
  bullet is. The consequences fall out rather than being written: 9x19 ball 1.05, 7.62x51
  M80 2.7, a buckshot pellet 0.11 — a ball has no orientation to lose — and a flechette
  about 14, which is why darts are notorious for losing the plot against the first thing
  they touch. This is the term the published length was introduced for: 9x19 7N31 read
  1.05 off its mass, i.e. a sphere that no barrier could ever turn, against 1.44 off its
  measured 13 mm.
- **`tan θ`, obliquity** — an angled face loads one side of the nose before the other,
  which is the systematic reason a projectile leaves a barrier turning at all. θ is
  measured from the normal, with the same `AngleMinCos` floor the path uses.

Nothing is subtracted. A real bullet does re-stabilise in air over tens of metres, but
the case this exists for — a row of barrels, a car, a stud wall — is metres, and a decay
term would need a time of flight the model never sees.

**What yaw then does, and only this:** the area the projectile presents.

```
A_eff = A_cal + yaw · (A_side − A_cal)          A_side ≥ A_cal always
d_eff = √(4·A_eff/π)
```

`A_side` is the broadside area from the same geometry as `L`, and the floor at `A_cal` is
geometry rather than a rule about shot: a fully expanded hollow point is short and blunt
and has nothing wider to turn into, and a round ball presents the same disc whichever way
it faces. Three readers, and no others: the Poncelet decay length `λ` (which is `m/A`),
the deflection (`m/A` again), and the steel branch's ballistic limit and core-fate test
through `d_eff`. Because the deflection already carries sectional density in its
denominator, a yawing projectile is thrown further off line by the expression as it
stands — no extra term, no extra constant.

**What yaw deliberately does not do.** It never touches the exit calibre. The projectile
did not get fatter, it is lying over, and writing `d_eff` into the exit state would hand
the wound model a bullet that had grown. It also does not shorten the wound channel's
neck: a bullet that arrives at flesh already sideways really would turn earlier, but the
client's channel formulas are required to match the server's baked ones, and the server
cannot know what the bullet crossed on the way. Both are listed under what is not
modelled.

**Calibration.** One anchor: a 9x19 ball through a vehicle flank — 3 mm of steel, `Work`
0.43, slenderness 1.05 — comes out **about half sideways**, which is the keyholing on the
target that forensic reconstructions of shots through car doors are recognised by. That
gives `YawGainK` = 1.1. `YawObliquityK` = 1.0 says the destabilising impulse roughly
doubles at 45°; it is a judgement and not a measurement, and the book says so where it is
written down.

What that produces for a 5.45 BS (3.68 g, 5.6 mm, 850 m/s) crossing 1 mm walls, which is
the case the whole subsection exists for:

| Wall | yaw in | A_eff, mm² | v in → out, m/s | Without yaw |
|---|---|---|---|---|
| 1 | 0.00 | 24.6 | 850 → 798 | 850 → 798 |
| 2 | 0.20 | 37.8 | 798 → 723 | 798 → 748 |
| 3 | 0.50 | 58.2 | 723 → 615 | 748 → 699 |
| 4 | 0.97 | 90.1 | 615 → 465 | 699 → 651 |
| 5 | 1.00 | 66.1* | 465 → 260 | 651 → 605 |
| 6 | 1.00 | 47.5* | stopped | 605 → 560 |

\* the fourth wall took a quarter of the speed, which is over `JacketStripWork`, so from
there on the calibre and the broadside area are the bare core's.

Six walls is three oil drums. The old model put the same round through twelve walls with
291 m/s still on the clock.

### Deflection

A projectile through a barrier does not come out on the line it went in on. The
resisting force is not exactly on the axis — the material is not uniform at the scale a
bullet meets it, and the nose is never loaded symmetrically — so some fraction of the
axial impulse arrives sideways and turns the trajectory by `J_lat / (m·v)`. With an
inertial resistance the axial impulse is itself `ρ·v·A·h`, the velocity cancels, and
what is left is a ratio of two areal densities:

```
tan Δθ  =  DeviationK · (ρ_barrier · h_path) / (m/A)   · (1 + DeviationDeformMult · Work)
                                                          ← only if the core died
```

Sectional density in the denominator again — the same quantity that decides how deep it
goes decides how straight it comes out. `DeviationK` is pinned so that a 9x19 through a
45 mm pine door leaves about two degrees off line, which is where the forensic
reconstruction literature puts a handgun bullet through a wooden door. Everything else
in the table is that number times a ratio:

| Through a 45 mm pine door | Deflection |
|---|---|
| .45 ACP, 14.9 g at 250 m/s | ~1.8° |
| 9x19 ball, 8.0 g at 380 m/s | ~2.0° |
| 5.7x28, 2.0 g at 716 m/s | ~3.3° |
| 7.62x51 M80, 9.5 g at 800 m/s | ~1.3° |

**Velocity does not appear, and that is a result rather than an omission.** Every
rigid-body route to a velocity term cancels. A purely inertial resistance gives the
expression above. A purely static one — the barrier's strength, acting for a transit
time `h/v` — deflects *slow* projectiles more, not fast ones. The gyroscopic argument
cancels twice: the overturning moment goes as `v²`, the spin's angular momentum as `v`,
and the time in the barrier as `1/v`. Physics is unanimous that a rigid projectile's
deflection is velocity-independent.

What actually makes a fast bullet worse through a barrier is that a fast bullet is the
one that stops being a symmetric rigid body. So velocity enters the deflection exactly
once, through the core's fate below, and it enters hard: a barrier that killed the core
throws what is left of it much further off. That also settles the practical ordering —
heavy and slow goes straighter than light and fast — twice over, once through sectional
density and once through deformation, and never the other way round.

Vanilla's own deviation (a per-material chance of a per-material random kick, the same
for a fragment and a .50) is replaced wherever the book claims a material. Where it does
not — a material with no body to it, like wire mesh — the game's draw is left exactly as
it was, because "no model of ours" must not silently become "no deflection at all".

### What the barrier leaves of the bullet

A plate strips a jacket, blunts a core and hands the flesh model a changed projectile.
A wall now does the same thing through the same code, because the difference between
them was never physical — it was that one of them had been written.

Whether the projectile survives the meeting intact is the **Taylor rigidity criterion**,
two-material form, exactly as the armor model asks it: the barrier's stagnation pressure
plus the share of its own strength that supports it, against the core's dynamic yield.

```
½·ρ_barrier·v²  +  DeformPlateSupport · HvToYield · Hv_barrier   ≥   HvToYield · Hv_core
```

Three consequences worth stating, because all three are checkable:

- **Wood does not deform bullets.** At 0.5 g/cm³ the stagnation pressure never reaches
  lead's dynamic yield at any speed a gun produces. This is why wood and water are the
  classic bullet-recovery media, and the model reproduces it without being told.
- **Steel does.** A lead-cored bullet on a steel sheet meets three times its own yield
  and mushrooms; a hardened core at the same speed does not. The separation is the same
  one the armor model is calibrated on.
- **Speed is what moves a core across the line.** A mild steel core is rigid against
  sheet metal at pistol velocity and dead against it at rifle velocity — which is the
  velocity dependence the deflection borrows.

What then happens to it goes through the same `ArmorExit` a plate uses, with the two
coefficients scaled by `Work`:

```
kDef  = CoreBluntK  · Work      how much blunter the dead core comes out
kFrag = CoreErosionK · Work     how much mass it shaves off in the hole
```

Both are pinned so that a barrier taking a third of the projectile's speed does exactly
what the plate constants do (`KDef` 0.2, `KFrag` 0.05). A rigid core is untouched: it
comes out with the mass, calibre and deformable fraction it went in with.

The jacket is the one place the two barriers genuinely differ. A plate always has a rim
for a jacket to shear against; thin sheet does not, and a hard core takes its jacket
through a tin wall and leaves it in a steel one. `JacketStripWork` is where that line
sits, and it is drawn on `Work` for the same reason everything else here is.

The changed state travels with the projectile for the rest of its flight, and to
anything it spawns. Mass and calibre live on the shot itself; the deformable fraction
has nowhere in the engine to live, so it is recorded per projectile and found again by
walking up the chain of parents — which also fixed the armor case, where a post-plate
projectile that outlived its frame used to revert to its cartridge's figure.

**And the exit speed has to be handed over at the moment the projectile is created.**
The engine builds a projectile's entire predicted trajectory when it is born, from the
direction and speed it is created with, and then overwrites its position and velocity
out of that table on every tick. A speed written into a freshly spawned child after the
fact therefore survives exactly until that child's first tick. At contact range this is
invisible — an impact inside the first tick is interpolated back towards the written
value, so most of the exit speed is returned — and at range it is total: a bullet
through a door arrived at a body thirty metres away with very nearly its muzzle speed,
and the barrier's deflection never bent the real flight path at all. Vanilla's own
deviation and ricochet work for precisely the reason ours did not: they are *arguments*
to the spawn, computed before it. So the exit speed and the rebuilt direction are laid
into those arguments instead, together with the spawn point, which vanilla places along
its own direction and which would otherwise put the child sideways of the hole it came
out of. Where the model has no deflection of its own — a barrier with no body to it,
like wire mesh — the direction is left to vanilla, because "no model of ours" must not
silently mean "no deflection at all".

Two consequences of that are worth stating because they are what a raid will notice.
Distance now costs what the barrier said it costs, so a round through a wall is weak at
range in a way it never was. And a shattered core is exempt: the engine builds one by
spawning N children from the same parent, and handing each of them the whole exit speed
would create energy out of nothing.

### Ricochet

Vanilla has one angle window for every surface in the game — between 42.5° and 80°
from the normal — and then rolls the material's chance against the cartridge's.
That says the same thing about concrete, water and a sheet of tin, and it makes the
bounce a property of the ammunition card.

Here it is a critical grazing angle per surface. With `α` measured from the surface
(0 = along it, 90 = square on):

```
α_crit(v) = α₀ · (V_ref / v) ^ q
```

Faster is not better for a ricochet: a bullet arriving quickly loads the surface
hard enough to dig its own crater, or to come apart, before the surface can turn
it, which is why the forensic critical angles are quoted per velocity band and fall
as the band rises. `V_ref` is 400 m/s and `q` is 0.35.

Below `α_crit` it bounces, above it does not, and around it there is a band of ±25%
where the chance is linear — the surface is not a plane at the scale a bullet meets
it, and roughness is the one thing in this module that is honestly a die roll.
Vanilla's own limit of two ricochets per shot is left alone.

One gate sits in front of all of this for sheet metal: **a sheet can only throw
off what it could refuse.** Ricochet off steel is allowed only when the projectile
is at or under the sheet's ballistic limit along the **true line of arrival** —
same law and same per-encounter draw as the penetration verdict, but with no
obliquity floor. The floor answers an exit question: a graze that does get through
leaves by a chord its own calibre digs, not by an infinite slant. Refusal is not
an exit question — whether a sheet can turn a projectile away is decided by
everything the trajectory would have to displace, and at a graze that is
arbitrarily much. So a round that would punch through a roof does exactly that
instead of bouncing, and the same roof still skips the bullet that arrives spent —
or arrives at a few degrees of graze. The folk rule "thinner than the calibre
never ricochets" falls out as the special case it is, with the speed and the mass
in it.

For sheet metal the skip angle therefore emerges from the ballistic limit itself:
1.0 mm of tin refuses a 9x19 at muzzle speed once the slant passes about four
millimetres of steel, which happens below roughly ten degrees of graze — where the
forensic sheet-metal tables put it. The tabulated critical angles are left doing
their real work on the massive surfaces, where the gate is trivially open.

Bulk media are gated the same way, on whether the path at this obliquity would stop
the projectile. The first edition left them ungated, on the argument that a bounce
off wood or soil is a surface phenomenon — a trough dug and climbed out of — and for
a semi-infinite medium that is true and the gate changes nothing: the medium stops
the round, so it may bounce. What the argument missed is the thin bulk member. A
table top is 20 mm of pine, a standing shooter meets it at 10–16 degrees of graze,
and a P90 crosses that whole slant with most of its speed to spare — there is no
trough to climb out of when the far face is nearer than the stopping depth. In play
that read as tables mirroring rifle fire, and it is the observation the gate's
extension came from. Surfaces, logs and walls keep their bounces; planks stop
pretending to be armour. Zero-cost crossings (water, mud, mesh) are not gated at
all — refusal does not apply to something that never resists, and their bounces
live on their own classes.

Wood also left the shared "Soft" ricochet class over the same raid observation. The
25–30° critical angles in the forensic tables belong to yielding granular ground —
soil and sand roll a bullet out of the trough — while wood's fibres cut instead of
yielding and its tabulated angles sit at 12–17° for handgun rounds, less at rifle
speed. The book now carries a `Wood` class at 15°; at P90 velocity that scales below
a standing shooter's table-top graze, which together with the refusal gate is what
retired the mirror.

What leaves is slower and flatter:

```
k_r        = Retention · (1 − RicochetLoss · α/α_crit)
tan α_out  = RicochetFlatten · tan α_in
```

Retention is highest at a grazing bounce and lowest right at the critical angle,
where the projectile has nearly buried itself before coming out. The shipped values
put a hard surface between 80% and 40% of the impact speed, which brackets the
50-80% the forensic literature reports for shallow ricochets off concrete, and a
soft one at half that. The departure being flatter than the arrival is one of the
few things that literature is unanimous on, and scaling the normal component of the
mirror reflection by 0.5 is the same statement as the tangent relation above.

The shipped critical angles are 17° for hard surfaces (concrete, stone, asphalt,
steel, tile), 25° for soft ones (soil, gravel, wood) and 7° for water — the last
being one of the best-measured numbers in the whole ricochet literature. Materials
that bounce nothing (glass, cloth, cardboard, wire mesh) say so explicitly rather
than by omission.

### What stays vanilla

Water's penetration (a medium of unknown depth, and vanilla's huge deflection is a
fair reading of that; only the bounce is ours), gratings (whether the bullet went
between the bars is honestly stochastic geometry), tall grass (vanilla gives it no
settings at all), tyres, the default collider an unconfigured object gets, and
every material that belongs to the body and armor models. Each of them is named in
the book with a mechanism of `vanilla`, so a material left out by accident and one
left out on purpose can be told apart.

A `vanilla` preset is a statement about the preset, not about the object: the
resolution layers run first, so a collider on one of these whose own name says what it
is made of — `MetalNoDecal` is 209 colliders saying `metalthin` — is that material and
never reaches the vanilla branch. What stays vanilla is what nothing said anything
about.

Fragmentation against an obstacle does **not** stay vanilla, and it is the last
thing here that stopped being a roll. Vanilla rolls the cartridge's chance against
the collider's, and a projectile that loses replaces itself with fragments carrying
`0.7 / MaxFragments` of its speed — a flat 77% velocity loss, which is 95% of the
energy. A measured raid put that at sixty-three events, every one landing on exactly
23.3% of the arrival speed, the worst of them a 5.45 steel core "destroyed" by
0.7 mm of sheet metal the model had priced at a 6% loss. It is decoration rather
than material, too: one scene object carried a 0.65 fragmentation chance where its
own preset says 0.07, so two bullets in three came apart on that one prop.

What happens to a projectile in a barrier is already computed, so it decides this
as well: a core that merely mushroomed is modelled as mushroomed — blunter and
lighter through `ArmorExit` — and only a core that **shattered** has stopped
existing as a projectile.

The consequence is worth stating plainly rather than discovering later: with the
shipped book that is nearly never. Shattering needs a brittle core — tungsten
carbide, above 1000 HV — meeting a face hard enough to crack it, and of every
material in the book only loose aggregate clears that ratio. Environment
fragmentation therefore all but stops happening. That is the correct reading of "a
bullet does not disintegrate on tin"; what it costs is the real case at the other
end — a soft rifle bullet coming apart against thick steel — which the model
currently expresses as heavy deformation and mass loss rather than as pieces.
Vanilla still decides for any material the book does not claim.

## Blood and trauma

### Volume and thresholds

Blood volume is a separate resource, not a health pool. Every character has one body:
`Body mass, kg` 85.5 — the mean of 4 082 US Army men in the 2012 anthropometric survey
(ANSUR II, computed from its public data) — and the volume is that times
`Blood per kg` (70 ml/kg, Nadler / ATLS): 5 985 ml. The same mass is Sturdivan's `W`
in the simple blunt-trauma criterion and scales the oxygen debt. The stages are
the four **ATLS** classes of hemorrhagic shock, expressed as remaining fraction:

| Remaining | ATLS class | In game |
|---|---|---|
| ≤ 85% | II | tachycardia, stamina penalty |
| ≤ 70% | III | tremor, tunnel vision, heavy stamina penalty, damage vulnerability |
| ≤ 60% | IV | pre-coma: cyclic stun, desaturation, no sprint or jump |
| ≤ 50% | — | death, always (a backstop) |

The tiers are a reading of the volume. What kills is the circulation
([Shock](#shock)): its collapse comes at about 38% lost under full reflexes, so the
fourth tier is reached alive only by a body whose death is switched off. Blood
pressure is the second resource beside the volume, shown the way the game shows
hydration — icon, value, a smaller "/max" — as a percentage of the resting mean
pressure: the HUD on the line under the volume, the Health tab in the vanilla
blood-pressure slot, with the volume (a red drop, the bleed rate as the game's falling-rate
arrow) on the row beneath it. It turns to the warning colour under `Shock line`
(45 mmHg of `MAP at rest` 93 — 48%; below that line Guyton's dogs died). The two disagree on
purpose: at 25% lost the pressure still reads 93%, and the tier is already III.
Out of a raid, where nothing ticks, the pressure is the one the reflex settles at.

A profile written under another body (the 5 000 ml before the body mass) carries over
as the share of it that was left.

Bleedings do not damage HP at all. They move blood.

### Circulation

A wound bleeds by pressure, and the pressure is what the circulation can hold with
the blood that is left. Guyton's venous return (Guyton & Hall ch. 24; Magder 2016,
2022): the blood splits into an **unstressed** volume that only fills the vessels and
a **stressed** volume that stretches their walls — about 30% of it at rest
(`Circulation: stressed volume share`). The mean filling pressure is the stressed
volume over the compliance, venous return is that pressure over the resistance to
return, and with the right atrial pressure near zero the heart pumps what returns:
the **output is proportional to the stressed volume**. The sympathetic tone `σ`
moves unstressed volume into the stressed one (venoconstriction) and raises the
peripheral resistance:

```
V_u(σ) = V_max·(1 − s₀) − σ·V_max·(L_c − s₀)       unstressed volume
φ      = max(0, V − V_u(σ)) / (s₀·V_max)           filling, 1 at rest
CO     = CO₀·min(1, φ)                             cardiac output
p      = min(1, φ)·(1 + G·σ)                       mean pressure / resting
σ_t    = clamp01((1 − p)/w)                        the baroreflex
dσ/dt  = (σ_t − σ)/τ_r                             its lag
```

`L_c` (0.425, `Circulation: collapse loss`) is the loss at which output and pressure
reach nothing under full tone — Guyton: both fall to zero at 40–45%; the tone's
reserve is `L_c − s₀`, 12.5% of the volume (below the 18 ml/kg of extreme activation,
which fig. 24-1 does not reach). `τ_r` (30 s) is the reflexes' time to act — "maximal
within 30 s to a few minutes". The step is implicit in the target: the target falls
steeply as the tone rises, and an explicit step longer than a few seconds rings.

So the heart does not stop pushing — it has nothing to be filled with. A wound
that drains faster than the reflex can recruit the reserve empties the stressed
volume first; without any reflex 30% lost is already zero output (Guyton: without
the reflexes 15–20% over half an hour is lethal, with them 30–40%).

At steady tone the model gives:

| lost | tone | output | pressure |
|---|---|---|---|
| 10% | 0.26 | 0.78 | 0.98 |
| 20% | 0.61 | 0.59 | 0.95 |
| 25% | 0.83 | 0.51 | 0.93 |
| 30% | 1 | 0.42 | 0.83 |
| 35% | 1 | 0.25 | 0.50 |
| 40% | 1 | 0.08 | 0.17 |

The output falls first and the pressure after it — the reflexes are tuned to the
pressure, not the output (Guyton; the Pulse engine holds the pressure to ~20%).

### Flow

A wound's flow is its rate at resting pressure times the pressure term and the share
its own hemostasis lets through:

```
Q_i = Q_i0 · p^γ · h_i(t)
Σ Q_i ≤ CO(φ)
```

`γ` = 1 (`Wound flow pressure exponent`): a wound tract through tissue is viscous
flow, `Q ∝ ΔP` (the Pulse engine models a wound as a resistance); 0.5 would be a free
orifice (Torricelli). The general vasoconstriction does not limit the flow — it holds
the pressure up and so *sustains* the bleeding; only the local spasm of a cut vessel
limits it, and that is not modelled ([Not modelled](#what-is-deliberately-not-modelled)).

Total loss per frame is capped by the live cardiac output: no number of wounds
can drain blood faster than the heart moves it, and the heart moves less as the
stressed volume goes.

Vanilla bleeding effects are reused rather than replaced, which keeps icons,
medicine, bot reactions and kill attribution working. The one custom state is
internal bleeding, which no dressing or tourniquet reaches — only a hemostatic drug
in the blood does ([below](#stimulants)). It can be switched off per faction.

**Internal means into a cavity, not merely untreatable.** The distinction decides
which wounds qualify, and it is the anatomy that decides, not the severity:

| wound | where the blood goes | in game |
|---|---|---|
| destroyed abdomen | peritoneal cavity, aorta / vena cava / iliacs | internal, a vessel: clots to a leak only at low pressure |
| BABT under a plate or helmet | thoracic cavity, cranium | internal, an organ: seals only at low pressure |
| blast barotrauma | lungs, gut | internal, an organ: seals only at low pressure |
| destroyed limb | out of the hole, femoral or brachial | heavy external, treatable |

A destroyed leg is the textbook indication for a tourniquet, and a junctional or
awkward one is what a hemostatic is carried for — both are in the game, so that
wound is a heavy external bleed. Making it permanent instead put a limb wound
beyond the reach of the exact items that exist to treat it, and double-counted
the femoral artery, which its own zone already covers ([Organs](#the-zones)).

Internal bleeds are stored one entry per causing hit, with the zone that opened
them, rather than summed into a single figure — the journal has to be able to
answer where the blood is going, which a running total cannot.

**Open: intracranial pressure.** Behind-helmet trauma really does cause bleeding
inside the skull, so the head belongs on the list. Modelling it as a volume drain
is nonetheless wrong in kind: an intracranial bleed kills by rising pressure in a
closed box at 100–150 ml, not by hypovolemia over litres. Left as a drain for
now; a proper ICP state with its own timeline and blackout is a TODO.

#### Open vessels

An opened artery carries more than its resting flow — the bed beyond it no longer
resists — but not without bound: the supplying artery limits it. The one
measurement of a full opening: a 6 mm hole in a swine femoral (Kheirabadi's
standard model) bleeds 15.4 ml/kg in 45 s of free bleeding, 0.34 ml/kg/s, 1.44 L/min
for a man against ~0.4 L/min through the common femoral at rest — `Open vessel flow
gain` 3.5. That one factor and the resting flows of physiology give the scale:

| vessel / organ | at rest, L/min | rate, ml/s | |
|---|---|---|---|
| aorta, heart | 5 (all of it) | 85 = CO₀ | the cap itself |
| infrarenal aorta, iliacs, vena cava (destroyed abdomen) | 1.5–2 / 0.7 | 40 | `Stomach destroyed bleed` |
| femoral | 0.4 | 23 | `Femoral artery resting flow` × gain |
| brachial | 0.12 | 8 | `Heavy bleed arm` (gain gives 7) |
| liver, parenchyma (grade V) | — | 3 | Holcomb, closed abdomen |
| spleen (0.15 of the hilum) | 0.3 | 2.6 (hilum 17.5) | `Organ: splenic artery resting flow` × gain |
| heavy bleed with no named vessel | — | 16 torso / 16 leg | no anchor; unchanged |
| light bleed | — | 0.8, dying down | Ivy |

The folklore that a femoral wound takes consciousness in 30–60 s and life in 2–5
minutes has no data behind it; the data (6 mm arteriotomy with gauze and pressure:
38 ± 25 min, 100% lethal — Acheson 2005, anesthetised swine on fluids) is far slower.
The model sits between them on purpose — a standing, fighting man without a
tamponade: the pressure holds for the first minute and the circulation collapses
in the third.

### Hemostasis

Every wound carries its own share `h` of the flow, by class:

| class | which | law | anchor |
|---|---|---|---|
| ooze | light bleed (the game's, the guaranteed one) | `h = h_done^(t/T_stop)`; stopped at `T_stop`, and the mod takes the game's effect off | Ivy bleeding time 1–9 min, mean 3.8 |
| vessel | heavy external, an opened aorta or heart, a destroyed abdomen | `h = 1` while `p ≥ p_clot`; below it a clot grows to `h_res` over `τ_clot`; above `p_rebleed` it is torn off, `h = 1` | Bickell, Stern |
| organ | liver, spleen, blast, blunt trauma | as a vessel, `h_res = 0` | closed abdomen, low sinusoidal pressure |

A light bleed's stop time is linear in the damage of the hit that opened it, from
`Hemostasis: light bleed shortest stop` (120 s) at `Guaranteed bleed min damage` (3 HP)
to `… longest stop` (480 s) at `Light bleed longest at` (30 HP), clamped beyond; with
no hit on record, the shortest. The flow decays exponentially and reaches
`Hemostasis: light bleed stopped at` (0.05) of itself at the stop time — at most
~120 ml at resting pressure. The time follows the wound because the bleeding time
does ("depends on the width and depth of the wound"); the 30 HP of the upper anchor
is a choice with no source ([Calibration](#calibration)). Nobody bleeds out of a
light bleed, and a bot stops spending bandages on one that has stopped.

A vessel clots when the pressure lets it: `Hemostasis: clot pressure` 0.45 (~40 mmHg —
a 4–5 mm aortotomy held there without fluids: all eight swine alive at 120 min, all
eight given fluids dead within 30–90 — Bickell), torn off above `Hemostasis: rebleed
pressure` 0.75 (Stern 1995: resuscitation to 80 mmHg bled more and killed more than
to 40 or 60, which did not differ). The clot starts in 15–20 s and holds within
minutes (Guyton ch. 36): `Hemostasis: clot time` 180 s to close, and an immature clot
still leaks `Hemostasis: clot residual` (0.1). That is hypotensive resuscitation —
a transfusion onto a clotted vessel raises the pressure and tears the clot — and it
follows from the model; nothing writes it separately.

A hemostatic in the blood ([Stimulants](#stimulants)) acts on an internal bleed as
before, and a bleed it acted on is torn by no pressure.

**Coagulopathy.** In deep shock the blood stops clotting as it should (Brohi 2007/2008:
acute traumatic coagulopathy in a quarter of casualties on arrival, base deficit ≥ 6,
mortality four to five times). While the oxygen debt is past `Hemostasis:
coagulopathy debt share` (0.5) of the lethal one — base deficit 6 is the LD25 of the
same series, about half the LD50 — a clot takes `Hemostasis: coagulopathy factor` (2)
times longer and leaks twice as much.

### Shock

The circulation kills in one of two ways.

1. **Collapse.** Below `Circulation: collapse MAP` (0.32, ~30 mmHg) the vasomotor
   centre fails (Guyton); a pressure that stays there `Circulation: collapse time`
   (10 s — consciousness goes 6–7 s after the brain loses its flow, Rossen 1943)
   is death. Under full tone that line is crossed at ~38% lost, and the faster the
   loss outruns the reflex the sooner.
2. **Oxygen debt.** Below `Shock: critical delivery share` (0.5) of the resting
   output the tissues can extract no more, and the oxygen use falls with the
   delivery: `dD/dt = VO₂₀·(1 − min(1, CO/(c_crit·CO₀)))`, `VO₂₀` 3.5 ml/kg/min. At
   `Shock: lethal oxygen debt` (113.5 ml/kg, the LD50 — Dunham 1991; Rixen & Siegel
   2005, the same in three species) the shock is irreversible. Check: swine bled of
   25 ml/kg ran up 122 ± 23 ml/kg in an hour (Rixen); the model held at that loss
   gives ~119. The debt is never paid back within a raid; a transfusion stops it
   growing.

`Death threshold` (0.50) stays as the backstop — more than half is fatal always — and
the countdowns (the HUD's "OUT", a bot's time to death) run to the collapse volume
under full tone, or the backstop if that comes first.

What the shipped model gives for one untreated wound (5 985 ml, 85 ml/s):

| wound | death | when | volume left |
|---|---|---|---|
| opened aorta (85 ml/s) | collapse | ~1 min | 63% |
| femoral (23 ml/s) | collapse | ~2¼ min, pressure still ~0.9 at 1 min | 62% |
| heavy, no named vessel (16 ml/s) | collapse | ~3 min | 62% |
| destroyed abdomen (40 ml/s) | collapse | ~1½ min | 62% |
| liver (3 ml/s) | oxygen debt, after it clots | ~1 h; tier III (30% lost) in ~11 min | 62% |
| light bleed | none | stops in 2–8 min, ≤ ~120 ml | — |

Death depends on the speed of the bleed only weakly: at these constants the reflex
(30 s) keeps pace even with the aorta, which bleeds for about a minute, and the volume
at death sits near 62–63% for every wound.

### Stimulants

Three of the game's stimulants stop all bleeding: Zagustin, AHF1-M and Perfotoran
carry the buff the game calls `RemoveAllBloodLosses`. When it activates the game
removes every external bleed at once and, while it lasts, refuses to open a new
one. A drug in the blood does not care which side of the skin a vessel is on, so
the same applies to internal bleeding (`Hemostatic stops internal bleeding`, on):
while the buff is active every open internal bleed keeps
`Hemostatic internal residual` of its rate — 0, closed, as the game closes an
external one — and a new one opens already treated, at that share or not at all.
A bleed the drug acted on is not acted on twice, and one it closed does not come
back when the drug wears off: the clot has formed, as the game's own external
bleeds do not come back either. The residual exists for anyone who reads the drug
as tranexamic acid — which reduces haemorrhagic death rather than abolishing it
(CRASH-2) — and wants it to slow a bleed rather than stop it.

Perfotoran is modelled on Perftoran, a perfluorocarbon emulsion that was a blood
substitute — an oxygen-carrying volume expander — not only a hemostatic. One dose
therefore also puts back `Perfotoran volume, ml` (400, the prototype's bottle) of
blood volume, through the same path as the blood bag. Stimulants that only restore
health over time (Propital, eTG-change, Adrenaline, PNB) do nothing for blood.

### Wounds

Any penetrating wound above a damage threshold bleeds, bypassing the vanilla
probability roll — a hole in you is a hole blood comes out of. Fractures come from
actual bone hits with energy behind them rather than from a damage-number lottery:

```
P(fracture) = clamp01( P(bone | limb segment) · ramp · multipliers )
ramp        = clamp01((E − E_min)/(E_full − E_min))
```

The bone term is per segment, because a femur and a tibia are not equally exposed,
and it is the same roll that decides whether the bullet stopped in the limb — a
round arrested by a femur and a broken femur are one event, not two dice. That
sharing is why the term is not free to be tuned for fractures alone: halve it and
limbs overpenetrate more often by exactly the same factor. It is one number
answering one physical question, and both consequences follow from it.

It is also the least anchored quantity in this section. It stands on the cross
section a long bone takes up in a limb rather than on any published series, and it
spent the mod's whole history unexercised — the fracture roll never reached it, so
nothing it produced was ever seen. The figures shipped today are half what they
were when they were first written down, on the evidence of the first raids in which
they did anything at all. What would replace the estimate: a gelatin or cadaveric
series reporting bone involvement per limb segment.

The outer clamp is not decoration. The ramp saturates at a few hundred joules, so
above that every multiplier on top of it — the one for a wrecked limb, the ones per
side — is pushing against a probability that is already 1. Rifle energies therefore
break the bone they find whatever those are set to, and the multipliers only bite in
the ramp's own range, which in practice means handgun and fragment hits. Where they
should bite is a question about `E_full`, not about them.

**A blacked-out limb is wrecked, not absent.** It has stopped doing its job; it has
not left the body, and nobody carries it to the surgeon separately. So it goes on
bleeding, and it goes on breaking — with a *higher* chance than a sound one, since
the bone in it has already been struck and the tissue that was bracing it is gone.
The game takes the other reading and refuses to fracture such a limb at all, so
this is a deliberate departure: the multiplier is a config parameter, and the
effect is added through the same call the game uses, only without that one guard.
A limb still above zero goes through the game's own path unchanged, so the
departure is confined to the case the game would have refused.

**The overflow is a rule of the game, not of the body.** Vanilla takes whatever a hit
carries past what the struck part had left, multiplies it by a factor of the source
(arms 0.7, legs 1.0, stomach 1.5) and spreads it over every surviving part by maximum,
each taking 0.7 of its share. No body works like that: a wound does its damage where it
is, and reaches the rest of the body through blood and through the organs it opened —
both already modelled here (the internal bleed of a destroyed abdomen, the central wound
reaching the chest, the organ zones). The spread is therefore a second route to death
on top of the model's own, and a blacked-out stomach makes it the dominant one: every
later hit to it lands whole on the head and the limbs, so a body shot nine times in the
belly died of a head that was never hit. The model neither needs nor replaces the
spread, so it is a choice rather than a parameter (`Damage overflow`): the game's
spread, the same spread at a chosen share per source, only into the attached part (arm
and stomach into the thorax, leg into the stomach; when the stomach is gone, a leg's
excess either stops there or, as its own mode, goes on to the thorax at both shares, as
a hit on the gone stomach itself would), only stomach into thorax, or none. A share is what lands in total, so the game's figures read 49, 70 and
105% and are the defaults. The damage to the struck part itself, and everything the
model derives from it, is the same in every mode.

Whether it bleeds *badly* is decided by what the channel crossed, not by what was
fired. A round does not carry a bleeding rate around with it: it cuts whatever was
in front of it. A channel of diameter `d` over a length `L` sweeps a plane of
`d·L`, and the vessels it opens are the ones that crossed that plane — a Poisson
process in the length of vessel per unit volume:

```
swept  = sqrt(4 · V_cavity · P / π)
P(art) = 1 − exp(−density_region · swept)
```

The cartridge is still in it, but through the channel it actually cut. Only the
density knows any anatomy, and it is kept in the regions the combat mortality data
is kept in: general torso, junctional (neck, groin, shoulder — where a vessel runs
and a tourniquet has nothing to squeeze against), limb, head. Calibrated so a
rifle round across a chest lands about where the old per-cartridge chance was.

The great vessels are deliberately absent from that term. The aorta and the vena
cava are in the mediastinum, and the retrohepatic vena cava runs *through* the
liver — which is why those wounds kill and why there is nothing to press on. They
are zones of their own ([Organs](#the-zones)) and open an internal bleed, scaled by
how much of the organ was involved, that no bandage, tourniquet or hemostatic
dressing reaches — only a hemostatic drug in the blood ([Stimulants](#stimulants)). The femoral and iliac arteries are zones too, and what they open is
certain rather than a density's chance. Counting them in both places would have
been the same vessels twice, once in a form a field kit closes.

### Stopping power latency

A body shot outside the central nervous system does not drop because it was hit.
It drops when it runs out — of blood pressure to the brain, of oxygen in it — and
that takes time: a man shot through the heart has seconds of purposeful activity
left (DiMaio, *Gunshot Wounds*, on survival time after cardiac wounds), and one
shot through a lung or the gut has longer. Only a wound of the brain or the upper
cord stops a body at once. The game takes a hit's health the instant it lands, so
every non-CNS hit stops on the spot, and a burst into the chest reads as a switch.

The damage lag (`Damage lag`, per side, off by default) separates the hit from the
moment the body gives the health up. The hit happens in full when it lands — the
wound, the bleeding roll, the pain, the events the AI reacts to, the ledger's row —
and only the health changes it makes (the struck part's, and the spill the overflow
rule decides past what the part had) are parked and handed back later to the same
call that would have taken them, followed by what the game does with a part at
minimum: destroy it, kill on a destroyed head or chest, kill on no health left.

```
cap(E)  = CapMax · (CapMin / CapMax)^clamp01( ln(E/E_lo) / ln(E_hi/E_lo) )
delay   = u · cap(E)        u ∈ [0, 1), drawn from the shot's own seed
```

`E` is the projectile's energy on arrival at the body — before armour, so a stop
and a pierce of the same round lag alike: what the cap describes is the round.
A hit with no projectile (a blast, a blow) takes the longest cap. The anchors are
a deliberate simplification — there is no published curve of incapacitation time
against energy — and are config: 9×19 at about 500 J → 5 s, .50 BMG at about
17 kJ → 0.2 s, log-linear between.

**What does not lag.** A hit whose organ zones decided something that cannot
wait: a lethal zone, a channel through any zone, a roll (arrest, avulsion) that
fired — the decision's own flag (`CriticalZoneDecision.NoLag`). The chest half of
a lethal cavity wound, which belongs to such a hit. A running condition's tick
(bleeding, dehydration), a fall and a self-inflicted harm, which are not wounds a
body fights on through.

**Overflow against health still owed.** When a second hit reaches a part that is
still owed a parked one, the game works out the second hit's spill against the
part's health as it stands — which does not yet carry the first. At delivery the
part has less to give than the game thought: the spill it could not see is the
part's shortfall at delivery minus what the game already spilled at the hit, and
it is spread then, by the overflow rule the hit was made under, over the parts
alive at that moment. Nothing is spilled twice and nothing is lost.

**A death hands back what is owed.** When the body dies of something else — the
head's share of a grenade landing first, a bleed — the health still parked lands
in the same moment, before the death: those hits were made, only not felt yet, and
a corpse with every part at full health beside the bleeding and pain they left is a
body that tells a false story. Only the health is handed back and the parts it
empties destroyed, as the game would; nothing more spills (the body is past
keeping what is left), and a head or chest emptied here is destroyed with the
death's own damage type, so the death that follows is the one already under way.
Only parts still standing take it: what was on its way to a part already destroyed —
by the lethal wound itself, or by health landed earlier in the same moment — is
dropped, and the ledger gives it up as it gives up any change that never landed. A
destroyed part has nothing left to lose, and on a dead body a row of nothing changes
nothing.

**A late death falls, it is not thrown.** The game pushes a fresh corpse with the
hit that killed it — that hit's collider, direction and point in the world. A death
the lag delivers comes seconds after any hit: the point is where the body stood
then and the direction where the shooter was, so the push would throw a body that
stood still sideways for nothing it can be seen to take. The round's momentum went
into the body when it struck (and is small beside the body's: a few N·s on some
80 kg); what falls later is a body that has run out, so a death on delivery gets no
push and the corpse starts from the body's own motion. A death at the moment of a
hit — including one whose flush hands back parked health — keeps the game's push.

The ledger keeps two times for every record, as the Ledger pattern does:
`created_at`, when the hit happened and its result was worked out, and
`effective_at`, when that result was applied to the body's health — its posting.
They are the same moment for a hit that did not lag; for one that did,
`effective_at` is its delivery. The screen orders a part's rows by `effective_at`:
the body gave its health up in that order, so the hit that emptied the part stands
first and a hit whose health landed on a part already gone stands after it, with
its nothing — instead of above it, as a wound that took no health from a part still
standing. The times themselves are not shown. A death on delivery marks the row
of the hit that delivered it.

Healing is posted too: health given back to a part a hit took health from — a
medkit, a stimulant, regeneration, surgery — is a record of its own, a run of it
one record whose `effective_at` moves on with each tick. A part healed back to
full keeps its hits on screen with the healing among them, where the game would
hide them and leave the pain and bleeding they caused standing on a whole part.

### Winded

A heavy blow to the torso knocks the breath out — a transient diaphragm spasm and
vagal response, not an injury. It happens well below the energies BABT reads as
trauma, and it happens whether or not the armour held, which is why it is its own
term rather than a side effect of damage.

The insult is the energy the torso actually received, in joules: the behind-armour
energy `E·BluntThroughput` for a blocked hit — the same quantity BABT is computed
from — and the temporary-cavity deposit for a penetrating one. Reading the stretch
component as the blunt insult gives the penetrating case its known physiology for
free: a pistol through-and-through sits below the Fackler sigmoid, deposits almost
no cavity and barely disturbs breathing; a rifle wound winds hard. Pellets landing
in the same frame sum into one blow before the ramp is read — eight buckshot
impacts on a vest are one strike to the chest, not eight small ones. Hits on
limbs, junctions and the head do not reach the diaphragm and are excluded.

Severity is a linear ramp between two configured energies. The onset (60 J) sits
where thoracic less-lethal impact studies (Bir) begin recording transient
respiratory disruption in volunteers, of the order of the historic 79 J (58 ft·lbf)
casualty criterion. Saturation (300 J) is calibrated at the edges: a blocked 12ga
slug on a steel plate (~430 J behind it) must saturate, and a blocked 9x19 on an
aramid vest (~220 J) winds about two thirds. A spent bullet dying in the far panel
of a vest (tens of joules) does nothing.

What severity `t` does: both stamina pools (legs and arms) are multiplied by
`1 − t` and their restoration is held for `t` times a configured maximum (10 s)
through the game's own downtime deadline — an empty pool with no restoration is a
player who cannot sprint, and the heavy breathing and sway follow from the vanilla
exhaustion machinery untouched. A bot does not run on stamina, so it receives the
mover's sprint-pause deadline for the same duration. What a bot then does about
the blow — a crouch out of the line of fire, or at full severity the daze — is the
wounded bot's behaviour ([below](#wounded-bot-behaviour)). The daze is deliberately
custom rather than the vanilla flashbang: the flash machinery wipes the bot's
enemy memory and posts a search point for its whole group, and raid testing had
entire groups standing dazed at walls, deaf to a visible player. Per-side
switches; the player's own is a section-7 choice.

Deliberately simplified: the ramp is linear because the volunteer data gives a
band, not a curve; the criterion is energy rather than chest-wall velocity (the
viscous criterion needs a deformation history no game hit carries); and the daze
is a fixed behaviour rather than a concussion model for the AI.

### Wounded bot behaviour

Everything above is what happens to a body. It changes nothing about what a bot
*does*, and the game's AI does almost nothing with it: it treats itself with a
medkit only (a tourniquet or a bandage in its pockets is loot), crouching, and drops
the treatment at any hit at all; its panic layer is dead code; it never puts fire
on a shooter it cannot see; scavs never leave a map. SAIN reads health only as the
four bands of hit points. Neither knows that a bot is bleeding out — and a bot that
fights on at full aggression with an arterial bleed and a tourniquet in its pocket
is wrong in exactly the way this model exists to fix. So the mod, which does know,
gives each PMC, scav, marksman, raider and rogue one more decision layer
(`Bot behaviour`, section 9; bosses, guards and cultists keep their own scripts).

**Priority, not replacement.** A bot's brain is a stack of layers; each frame the
highest one that wants the brain gets it. Ours sits at 72: above every combat and
patrol layer of the game (50–70) and of SAIN (20–24), below the reactions nothing
should override — the game's grenade, artillery and malfunction layers (78–80),
SAIN's threat and flash layers (80–85). It wants the brain only while it has a
plan; otherwise the bot is its own AI, unchanged. Its plans are carried out with
the game's own actions — heal, lay down, run to cover, go to a point, suppress,
hold, inject, throw — so animation, aiming and reloading stay the bot's own. Under
SAIN the layer tells SAIN its own layer is not running while ours is, which is what
SAIN does itself when it loses the brain; otherwise SAIN's mover and aim keep
running over ours and switch the game's mover off.

**What the bot reads.** Its blood volume and the rate it is actually losing it
(the measured drain, [Flow](#flow)), which bleeds are open — heavy, light, inside,
an opened artery —, whether its legs carry it (a broken or wrecked leg, the
hypovolemic sprint ban, paralysis), how winded it is, whether it is being shot at,
and what its pockets hold, by what each item does rather than by what it is
called: stops a heavy bleed, stops a light one, a hemostatic, health, a splint.

**Time to death** is the volume above the collapse volume under full tone (or the
backstop, if that is higher — [Shock](#shock)) over the present rate:

```
t = (V − f_out · V_max) / Q
```

Linear on purpose. The real flow falls off with pressure ([Flow](#flow)), so `t` is
the pessimistic figure and a bot errs towards fearing early, which is the right
side to err on. Below `Noticed blood loss` (0.1 ml/s) nothing is bleeding to the
bot.

**Understanding takes a moment.** A wound is not understood when it happens: the
bot acts on a bleeding a drawn 2–6 s after it starts (`Awareness delay`), and at
once when the loss takes it a blood-loss stage down — that is felt.

**The plan**, in this order:

| plan | when | does |
|---|---|---|
| Dazed | winded to full severity | falls back from the shooter; if it saw them, fires blindly at a point on a 1 m circle round their torso |
| Hemostatic first | a hemostatic carried and not acting, and the bleed is inside or `t` < 90 s | injects it where it stands |
| Prone and heal | something stops the bleed, and `t` < 60 s or it cannot move | lies down and treats it lying |
| Hide and heal | something stops it, time to spare | runs to cover hidden from the threat (walks, out of a fight), treats it there |
| Await medic | nothing stops it, a comrade with something that does is on his way | lies still, waits |
| Run to exfil | nothing stops it, legs work, an exit reachable before `t` | heads for the nearest exit by path and leaves the raid there |
| Last stand | nothing stops it, nowhere to go, and `t` < 60 s or it cannot move | lies down, calls for help, fights from the ground |
| Tired of this | a last stand, a grenade, an enemy within 10 m, a once-per-raid 5 % roll | pulls the pin and keeps the grenade |
| Panic | fear past 0.9 (once per 30 s) | flat on the ground for 3 s |
| Winded: take cover | winded ≥ 0.3, or a blocked hit past the middle of the BABT band | crouches into near cover; ≥ 0.7 with no cover within 8 m, lies down |
| Medic buddy | a comrade within 40 m bleeds with nothing of his own to stop it, this bot carries what does, no enemy in sight within 30 m | goes to him, crouches at his side, treats him with its own item |
| Unseen sniper | shot at, no enemy known, no origin to the shots | flat at once; after 4 s crawls to cover without standing |
| Leave the fallen | in a fight, a comrade killed within 15 m in the last 10 s | to cover away from where he fell |
| Withdraw | in a fight, fear past 0.7 (until it is back under 0.4) | to cover at least 25 m from every enemy it knows of |
| Limping holds | in a fight on legs that cannot run | holds from cover, shoots what it sees, splints the leg when it can |
| Under fire | shot at by someone it cannot see | cover, then a burst at where the shots came from |
| Cautious | in a fight, fear past 0.4, the enemy out of sight | holds from near cover instead of going after him |

An enemy in sight within 10 m is fought by the bot's own AI rather than hidden from
or lain down in front of — unless `t` is under the prone horizon, where treating
the wound is the only way to live. The horizons are anchored where they can be: 90 s
for the stimulant against a tourniquet is the difference between a two-second
injection with no limb to reach and the five to seven a tourniquet takes, worth
having only when those seconds matter; 60 s for lying down is the time a man with
an arterial bleed has to do one thing (an arterial torso bleed at 16 ml/s takes
2.5 l in about 2½ minutes); the 300 s that makes a bleed life-threatening is what
decides only whether the bot calls for help. The walking and sprinting speeds that
decide whether an exit is in reach are a walk and a sprint, 1.5 and 5.5 m/s.

**Medicine by need.** First aid picks by what is wrong: a tourniquet or a
hemostatic dressing for an arterial bleed, a bandage for a light one, a splint for a
fracture, a medkit for health — the single-purpose item before the kit, which takes
longer and spends resource. The stimulant is chosen the same way: a hemostatic while
anything bleeds (inside included), a health stimulant while a part needs health, the
game's own pick otherwise. The game drops a bot's treatment at any hit and makes it
wait; under this layer only a hit of 20 HP or more does that (the game's own
threshold for a hit that scares a bot), or a bot treating itself under fire never
finishes.

**A comrade treats a comrade.** The game has an action for one bot to treat
another, but only its medic boss uses it and it is a script: the target's health is
restored in full. Here the medic's own item goes through the patient's own med
effect — the effect a body gets from its own hands, with the item's time and cost —
so a tourniquet from the medic's pocket closes the patient's arterial bleed in the
seconds a tourniquet takes, and is gone from the pocket when spent. A wounded bot in
cover or on the ground also asks its group for cover fire through the game's own
request, which a comrade answers with suppressive fire.

**Fear.** A running value 0..1 that a hit (+0.25), a bullet past (+0.05) and a
comrade killed (+0.3) raise, scaled by temper — a scav's 1.3 against a PMC's 1, and
under SAIN 1.5 for its timid personalities and 0.6 for its bold ones — and that
fades exponentially with a 40 s time constant. Two states put a floor under it: each
blood-loss stage 0.15 (a body losing its blood does not calm down), and being
outnumbered by the enemies the group has seen in the last 10 s, 0.5. Past 0.4 a
bot in a fight holds from cover rather than going after an enemy it cannot see; past
0.7 it falls back, until it is back under 0.4; past 0.9 it goes flat for 3 s. There
is no published curve for any of this — the numbers are the shape of a minute of
contact, set so that the thresholds are crossed by what should cross them: a single
hit changes nothing a PMC does; a hit with the three rounds that missed around it
makes him cautious; a comrade killed beside him on top of that sends him back.

**An armed grenade falls live.** Not a bot behaviour but a fact this one needs:
holding a grenade to throw is the pin out and the lever kept down by the hand, and a
hand that stops gripping lets the lever go. The game makes a held grenade vanish
with its holder; here whoever dies holding one drops it with the fuse running
(`Armed grenade drops on death`, section 2 — the player too).

## Ammunition normalization

Every round in the database, including rounds added by other mods, is re-derived
from its physical data at server start.

### What the number on the card means

A hit has no single damage value: the same round does 110 or 235 depending on how
much of the body it crosses. The card therefore quotes one defined test rather
than an average — a **perpendicular hit into the centre of the chest of a gelatin
manikin at 5 m**: 250 mm of tissue, the anteroposterior chest depth of an adult
male, at muzzle velocity, with no oblique lengthening of the path. Everything
else in the model is the same code as in a raid, and 250 mm sits close to the
median chord a torso hit actually produces, so the card reads as a typical
centre-mass hit rather than a best case.

The depth is `BodyDepthMm` in the server config. It only ever affects the
displayed value and the fallback damage when the physics model is off; a real hit
deposits along the collider chord it actually crosses.

The number is therefore **a ranking, not a contract**. It exists so two cartridges
can be compared under identical conditions; it is not a promise about any
particular raid hit, and a hit that lands above or below it is the model working,
not a bug. How far off it can be, and why:

- **The chord.** The card assumes 250 mm of tissue. A grazing hit crosses a few
  centimetres and deposits almost nothing; an oblique shot through a torso can
  cross 400 mm and deposit more than the card. This alone spans roughly 0.1× to
  1.5× the card value.
- **Distance.** The card is at muzzle velocity from 5 m. At 200 m a rifle round
  has lost enough velocity that both the crush and the stretch terms are down —
  tens of percent, more for light fast bullets.
- **Anatomy.** Organ zones multiply what the chord deposits: the same chest chord
  reads differently through lung, liver or heart. Limb hits stop in bone or exit
  early.
- **What armour left of the bullet.** After a plate, the round arrives slower,
  deformed and sometimes lighter; the card knows nothing about armour.

So "the card says 110 and the raid log says 95" is not a defect report — it is a
hit at range, or off-centre, or through less body than the reference chord. A
defect report is a raid hit whose damage cannot be reproduced from its own logged
physical state (`events.log` carries the full layout per hit).

### Bullet construction

Three numbers describe what a projectile is made of, because one cannot describe
both a jacketed lead ball and a tungsten dart:

| | meaning | example |
|---|---|---|
| `X` | deformable fraction | M80 FMJ 0.25, soft point 0.70, hollow point 0.90 |
| `CoreAreaFrac` | core frontal area / bullet frontal area | M993: 5.5 mm in 7.85 → 0.49 |
| `CoreMassFrac` | core mass / bullet mass | M993: 91 gr of 128 → 0.71 |

They come from the reference book, keyed by the cartridge's own name — a bullet is
the same bullet in every pack it ships in, and a statistic taken over whatever
cohort an install happens to have gave clones of one cartridge different physics.

A core is only recorded when its mass or diameter is published, and an **area**
fraction only when the core is hard enough to keep its shape against a plate. That
line runs between the M855 and the M855A1: same case, same 62 grains, same calibre,
but 40 HRC of steel tip upsets on the face of the panel and 58 HRC does not.

The book can also carry a measured **length**, `LengthMm`, which nothing in the
game database holds at all. It is optional and partial by design; where it is
absent the geometry infers a length from mass over calibre. The server bakes the
card's damage through whichever of the two applies and ships the published figure
to the client with the rest of the per-cartridge data, so both halves compute one
channel. See [Bullet length](#bullet-length).

The book can also override the **mass**, which it otherwise takes from the card.
That exists for one shape of cartridge: a sabot round leaves the barrel as its
penetrator alone, so a card listing the whole projectile at the velocity only the
penetrator reaches describes something that never arrives — and it shows up as an
energy the case cannot deliver. The mass that belongs there follows from the two
figures that do hold: the calibre's own service energy and the stated velocity.

The book can also carry a published **propellant charge**, `ChargeG` — seven cartridges
for now (7N6, M855, M193, 57-N-231, M80, 57-N-323S, 57-N-181S). Nothing in this mod
reads it. It goes out with the per-cartridge data as `Mc`, beside `Ml`, the card's mass
before a mass override — what actually leaves the muzzle, sabot included — for a recoil
model that needs the whole of what the shot throws out; the wound has no use
for either.

For cartridges the book does not name — modded ammunition, mostly — `X` is inferred
as a percentile blend within the caliber cohort (specific damage positive, specific
penetration negative; the vanilla fragmentation chance used to be a third component
and is gone — the model derives fragmentation itself, and feeding the game's
opinion of it back into `X` would be circular), and the core is read off how far
the round's penetration sits above what its energy density buys. At the cohort median
that comes out monolithic, which is the truth for most of them. Cohorts smaller
than a threshold fall back to a global regression.

### Buckshot

Pellet mass is derived from lead density and nominal pellet diameter, and pellet
count from charge mass divided by pellet mass. Vanilla puts eight pellets into
almost everything, which under-loads small buckshot by a factor of two to four.
Flechettes are steel and keep their shape, so they take a low `X`: deep, narrow,
poor at wounding.

### Muzzle velocity by barrel length

A cartridge has one `InitialSpeed` in the database, and the barrel it is fired
from moves it. Velocity against barrel length follows Le Duc,

```
v(L) = v∞ · L / (L + C)
```

so the modifier a barrel of length `L` carries is relative to the reference barrel
`L_ref` of its caliber — the service weapon the cartridge's `InitialSpeed` is
quoted for, so a barrel that length changes nothing:

```
percent = 100 · [ (L / (L + C)) / (L_ref / (L_ref + C)) − 1 ]
```

`C` is fitted to a published barrel-length ladder where one exists, and derived
from case capacity otherwise (`1.67·V_case / A_bore`, worth about ±35%). Both,
along with `L_ref`, are per-caliber entries in the reference book.

Two things about those entries are worth stating because both have been wrong in
practice. `L_ref` has to be a barrel something chambered for the cartridge
actually has: the .50 AE was entered against 400 mm, a length no Desert Eagle —
the only gun that fires it — comes near, and every Desert Eagle in the game paid
13% of its muzzle velocity for that one number. And the case rule is a rule of
thumb that a small bottlenecked case at high pressure breaks: it derived 94 for
the 5.7x28, which puts the Five-seveN 24% below the P90 where FN publishes 9%,
so that caliber carries a measured 24 fitted to the maker's own pair instead.
Where a case-derived constant produces a modifier that measurement contradicts,
the constant is what is wrong.

**Which part the length model applies to** is decided from the item database, not
from what the item is called. Vanilla names every barrel `barrel_*`, but weapon
packs register clones through WTT's item service, which names them
`[Pack]_(whatever the locale says)`, so a naming test misses every modded barrel
in the game. A part is a barrel when its class is Barrel, or some weapon lists it
in a `mod_barrel` slot, or it carries `CenterOfImpact` and `ShotgunDispersion` —
the two properties that in the whole vanilla database belong to barrels and whole
weapons and to nothing else. Length and caliber are then read off the item's name
and locale text, in millimetres or inches, and a caliber is matched either by its
dimensions or by the trade names in the reference book (".300 Blackout",
".338 Lapua"); a name claiming two calibers decides nothing and the slot graph
votes instead. A barrel sold under a rifle's name rather than a length — "MK-12
Mod 0 Barrel" — takes that rifle's barrel, by the same prototype match the
weapons use.

**A weapon whose barrel does not come off** has no barrel item to read, and its
length exists only in the prototype it is modelled on: the reference book carries
one per such weapon, keyed by the template's name. A pack that rechambers a
vanilla weapon rewrites that key — an AKS-74U reappears as
`[Pack]_(Kalashnikov AKS-74U .300 Blackout Assault Rifle)` — so two further
witnesses are asked, in this order:

- **The model it is drawn with.** A rebrand that ships no model of its own is
  the weapon it is drawn as: same geometry, same barrel, and a rechambering does
  not move the muzzle. Where a pack item and a weapon the book knows share a
  prefab, they share a length. This outranks the name, because what a weapon is
  built as is a fact and what a pack writes on it is a claim: the item called a
  Century Arms Draco wears the vanilla AKS-74U and is 206.5 mm, where the real
  Draco — a Romanian PM md. 90 derivative sharing nothing with it but a name —
  is 311 mm.
- **The prototype's own name**, matched against what the item is *called* and
  never against what is written about it. Whole names only, longest first: an
  AK-12K is not an AK-12 and its barrel is shorter, so a prefix does not count.
  The description is excluded because it is prose and prose names other guns —
  the AS-1 is a bullpup built on an AK-74M whose card recounts the trials the
  AK-12 went on to win, and reading that as "this is an AK-12" would be luck
  rather than reasoning. A barrel's description describes that barrel and is
  still read for a length; a weapon's is a history lesson.

A weapon that is neither drawn as something known nor named after anything known
keeps whatever modifier it shipped with rather than borrowing a neighbour's.

**A part with the barrel built into it** — an MP5SD upper receiver, whose ported
146 mm barrel exists as no item — has no length to read and no model to apply: its
gas ports, not its length, are what put the round below the speed of sound. Such a
part is recognized structurally: it owns the muzzle slot, and no weapon that can
mount it has a barrel item anywhere in its tree. Its figure comes from the
reference book as the total the weapon should end up at, and because the game adds
the weapon's own modifier to the part's, the part is given the difference:

```
part = TotalPercent − percent(host weapon)
```

**Muzzle devices** — brakes, flash hiders, suppressors — are clamped to
`DeviceClampPercent` (2%), which is about what a can or a brake is worth. The
clamp requires positive evidence that the part is one: its class, or the muzzle
slot it sits in. Anything the database does not identify keeps its modifier and is
listed in the report instead, because the two mistakes do not cost the same. A
barrel mistaken for a brake gives an 8.5 inch .300 BLK the ballistics of a
16 inch one with nothing on screen to say so; a handguard mistaken for something
unrecognized costs a line in a report.

### Grenades

Fragment mass and initial velocity come from open-source prototype specifications;
the diameter used by the wound model is that of the equivalent steel sphere,
`d = (6m / ρπ)^(1/3)`. Blast strength scales from the actual explosive charge by
the cube-root law:

```
Strength = Strength_anchor · (charge / charge_anchor)^(1/3)
```

Fragment count is left alone for performance reasons, so a grenade's lethality
comes from fragment physics rather than fragment quantity.

## Calibration

The free constants were fixed against a small number of anchors rather than tuned
to feel:

- channel depth: 9 mm FMJ reaching roughly half a metre of ordnance gelatin
- permanent and temporary cavity per HP: the combat-mortality research figure of
  about **2.3 rifle hits to the torso (85 HP) to incapacitation** — roughly 37 HP
  a hit. The two constants (`WoundVolumePerHp` 381 mm³, `TcEnergyPerHp` 74 J) are
  one calibration and move together. They used to be anchored to the vanilla
  damage of two cartridges (9×19 PST ≈ 54, 7.62×39 PS ≈ 57), which calibrated the
  model to the game's own invented numbers; against the research anchor the
  permanent-cavity share roughly doubles and the stretch share falls to about a
  third, so pistol rounds (almost all PC) gain relative to rifle rounds (much of
  whose damage is TC). This is a whole-balance change, and its verification is a
  raid, not an argument.
- penetration scale: M61, M995 and PS mapping close to their vanilla ratings
- armor classes: the specific energy of each GOST class's test cartridge
- blast: one reference grenade's vanilla strength against its real charge
- circulation: the two constants of the reflex that no measurement gives directly —
  `Circulation: vasoconstriction gain` (1.0) and `Circulation: baroreflex saturation`
  (0.08) — fitted to exactly two points of Guyton's loss curve: the pressure held to
  0.95 at 20% lost (the Pulse engine's validation: the pressure holds to ~20%), and
  half of it at 35% (the 45 mmHg line). At full tone the second fixes the gain alone,
  `0.25·(1 + G) = 0.5`; the saturation is then whatever holds the first, 0.08 (0.15,
  the first estimate, gives 0.91 at 20%)
- light bleed: the upper anchor of its stop time, 480 s at 30 HP, is a choice — the
  bleeding time depends on the wound's width and depth, and no series ties it to a
  damage figure; the lower one is the guaranteed bleed's own threshold at the low end
  of Ivy's range

The armor constants follow a stricter rule — **strengths are published, free
constants come one per failure mechanism**, derived in a fixed order so that no
constant absorbs another's data (the derivation is repeated by CalibrationTests
against the shipped values):

0. **The projectile first.** Every constant below is fitted through a core, so the
   core has to be right before any of them mean anything: 5.3 g at 6.2484 mm and
   **570 HV**, measured, where the ladders used to assume 730 HV — which is what
   the same database measures for *tungsten carbide*. Hardened steel AP cores come
   in at 570 (.30 M2 AP), 595 (14.5 B-32) and 630 (.50 M2 AP). Re-reading it, plus
   the jacket-carry rule above, moved `DuctileK` from 4.69 to **2.64** and the
   hardness exponent from 1.32 to **1.96** without either changing what an AP round
   does to a plate — the two errors had been cancelling.
1. `DuctileK` from the RHA V50 ladder alone; the steel-certified Russian plates and
   titanium's own ladder point are then checks, not inputs.
2. `HoleGrowthK` from the mild-steel ladder — which identified it only as a
   bound; see "The ballistic limit" for what that ladder's shape actually says.
3. The hardness term, in two halves along the core's fate (see "The ballistic
   limit"). The **rigid** half keeps its whole derivation: the exponent from what
   separates hard plate from mild against the same core, the floor (0.30,
   anchored on a 7N21 against aluminium and bounded above by the RHA ladder's own
   factor, past which a softer plate would out-earn a harder one), the ceiling.

   The ceiling was 4.5 and its anchor was **circular**: the two steel pistol rungs
   it stood on are *computed*, solved from their own class's cartridge at this very
   clamp, so any ceiling produces a thickness that clears the certificate and the
   certificate confirms nothing. Sweeping the clamp from 4.5 to 1.0 moves not one
   certified product in the corpus — they are ceramic, fibre, or met by an AP core
   the clamp never reaches. What pins it is the single certificate where a soft core
   meets a hard plate: a 0.25-inch AR500 plate against six shots of M80 ball, 9.5 g
   of lead alloy at 847 m/s into 580 HV steel. That plate holds down to 2.077 and
   fails below, so 2.08 is the floor it demands and the value sits on it, as
   `FibrousK` sits on its own. At 4.5 the same plate read 47% over its certificate,
   and 6.5 mm of titanium stopped a .50 BMG. The two computed pistol rungs were
   re-solved at the new clamp: 1.3 → 1.9 mm and 1.7 → 2.5 mm.

   The **dead-core** half is new, and every one of its constants is a window the
   corpus pins from two sides, with the value sitting inside and CalibrationTests
   probing both walls:

   - `DeformCoreMaxHv` **480**, window (390, 570): the pre-1989 PS core deforms
     on titanium (6B3TM passport) and the 570 HV M2 AP is rigid through the
     whole RHA ladder, top rows included — which is also what keeps the ladder
     deriving one constant, since a mid-ladder branch flip would tear the
     per-row solutions apart.
   - `DeformPlateSupport` **0.14**, window [0.096, 0.199): below it titanium's
     stagnation pressure alone is 109 MPa short of crushing the PS core at
     720 m/s; at the top the 9x18's 250 HV core would die on a Бр1 panel at
     335 m/s and the Бр1/Бр2 rungs stop being distinguishable.
   - `DeformSpreadExponent` **0.33**, window [0.323, 0.405]: the smallest value
     at which M80 still drives the AR500 certificate up to the ceiling it pins,
     bounded above where the 6B3TM would start stopping the SVD its passport
     sends through. Sits just over its own floor, as the ceiling sits on the
     AR500's.
   - `DeformFloor` **1.05**: a core that dies on the face loads the plate over
     more than its calibre, never less — 1.0 is the physical floor, and the
     6B3TM passport demands 1.035; it sits just above.
   - `BrittleCoreMinHv` **1000**: a material bound, not a fit — hardened tool
     steels end near 800 HV and the space above belongs to carbides and
     ceramics, which fail by fracture.
   - `ShatterRatio` **0.47**: a hair inside the one documented shatter, the 6B23
     certificate's 613/1300. One-sided — it says this ratio suffices and nothing
     about softer plates.

   What would close the windows properly is the experiment that varies core
   hardness against one plate: Anderson, Hohler, Walker & Stilp, "The influence
   of projectile hardness on ballistic performance", *Int. J. Impact Eng.* 22(6)
   1999 — 17 penetrator materials, one target, V50 each. No accessible copy
   exists; its published conclusion (effectiveness rises monotonically with
   hardness over 200–750 HV) is consistent with a threshold in the window but
   does not place it.

   One measurement did arrive after the fact and confirms the branch from
   outside the corpus. TNO's "deformation gap" (van der Jagt-Deutekom & Broos,
   PASS 2024, `10.52202/080042-0031`): the standard 30 HRC FSP starts to
   deform on UHMWPE helmet shells around 550 m/s, and the same FSP hardened to
   60 HRC never deforms — and penetrates **86 m/s more easily**. A projectile
   that dies on the face is easier to arrest than one that arrives intact,
   which is `DeformFloor > 1` measured by someone else, and the hardness
   boundary between the two behaviours sits between 30 and 60 HRC — bracketing
   the `DeformCoreMaxHv` window from both sides on an independent projectile.
4. `BrittleK` from the bare-tile DOP point read one-sided ("the limit is at or
   above the velocity fired"), with the ceramic certificates pinning where in
   the tile's band the constant sits — **0.98**, the smallest value at which
   every certified ceramic product without a recorded shortfall holds its class
   at the criterion the tests enforce (zero-of-five), the Бр4 Granit against
   the 7N10 binding. Since the backing became its own layer, the tile and the
   certificates agree — the 2.5× they used to disagree by was the backing's
   work hiding inside the constant.

   Two rules the value's history taught. The requirement is read at the
   *enforced* criterion, not the bare test velocity: the old 1.04 was derived
   at bare velocity, agreed with enforcement by coincidence, and outlived its
   own justification the day the backing data improved. And only products
   without recorded shortfalls may demand anything — a recorded miss is a
   documented gap (the erosion term, 3.2), and letting it bid would push the
   constant up to hide the very physics its entry documents. Re-deriving also
   re-measured every ceramic allowance: the backing fixes had left up to 13%
   of hidden head-room inside them, room a regression could have crossed
   unseen.
5. `FibrousK` on the certificates it has to satisfy, read as a floor rather than
   a fit — 28.8, with the sewn Бр2 package binding. It is no longer the mode with
   no ladder: ten para-aramid points now sit under it and derive 23.1, and the
   ladder cannot become the anchor until the thickness law is fixed, because on its
   own value a dozen certified plates stop holding their class. See "The ballistic
   limit"; this is now the model's best-documented weakness rather than its
   least-documented one.
6. The **packing exponent**, fitted against all of the fibre evidence at once —
   ladders at 0.48–0.72 packing, pressed plates at 1.0, sewn packages at 0.44 —
   and landing on **1.0**, which is to say the linear law the model already had.
   The two aramid ladders on their own solve 0.38 and agree with each other
   exactly at it; the same value moves every pressed plate from 12% away to 32%
   away, and the difference between a woven cloth and a unidirectional laminate is
   not only packing. What would settle it: one construction at three packings.

**What the fixture has never seen: a heavy large-calibre projectile.** Every point
behind every constant above is a 3.5–10.7 g core of 5.6–7.8 mm. A .50 BMG is 42 g
at 12.7 mm — four times the mass and one and a half times the calibre of anything
the model was fitted through — and against it the model reads plates far stronger
than they are. Two measurements say so, in the same direction:

- The model's own `v50` ratio between .50 M2 AP and .30-06 M2 AP against one plate
  is **0.65–0.74**. Published penetration says a .50 AP defeats about twice the RHA
  a .30-06 AP does at the same range, which for a plugging plate (`v_bl ∝ T`) makes
  the ratio **0.50**.
- Nothing worn on a body stops a .50 BMG, and the model has 13 mm of 6B5-15's
  ceramic holding one at 985 m/s head-on — above the 847 it arrives at, at every
  angle — and an ESAPI at 835, a coin flip. It also puts the 1980s 6B5-15 above a
  Level IV ESAPI, which is its own tell.

The gap is a factor of about 1.5 in `v50`, and it is not the hardness clamp: the
brittle branch has no hardness term at all and misses by the same margin. It is the
extrapolation itself. What closes it is `v50` rows at .50 calibre — the REL database
that supplied the obliquity trials above has them — read into the ladder alongside
the 7.62 rows, so that the `d` and `m` dependence is measured across a range instead
of assumed from one end of it.

**The obliquity the model is fed, as opposed to the law it feeds.** The secant law
is verified to 45°; what reaches it is the surface normal of whatever hitbox the
game's own raycast struck (`HitNormal` is `RaycastHit_0.normal` and nothing else).
Over 330 armour hits in one raid that angle never once came in under 14°, and its
median was 33°. No surface that ever faces the shooter squarely can produce that —
a cylinder hit uniformly across its width puts about 17% of hits inside 10°. Since
`v50 ∝ 1/cos θ` in every branch, a 33° median is a flat **+19% on every limit in the
game**, and the 60° tail doubles them. Whether the game's hitboxes are genuinely
that sloped or the plate zones are being struck on faces that are not the plate's is
open, and it is measured by the angle now printed on every armour line in the event
log rather than argued about.

The wound constants used to be anchored to vanilla for two cartridges, on the
argument that the model should change the shape of the damage curve rather than
every number. That argument lost: a model whose scale is calibrated to invented
numbers inherits their invention, and the research anchor above replaced it. The
sketch this came from carried a `TissueElasticity` term for the stretch damage;
in the model that role is split between two things that already exist — the
Fackler velocity sigmoid (whether stretch tears at all) and the organ-zone
severities from the AIS tables (how much a given tissue minds being stretched:
`KHeart`, `KLiver`, `KSpine` against the lung baseline). It is deliberately not a
third, separate knob.

## What is deliberately not modelled

- **The finer circulation.** The CNS ischaemic response (the 50 mmHg plateau before
  the collapse) moves the collapse by 2–3% of the volume and is left out; so is the
  hormonal phase (angiotensin, vasopressin — minutes to an hour) and the refill from
  the interstitium (hours to days) beyond the passive regeneration's 6 ml/min. A
  cavity's own tamponade is not a pressure; an organ's seal is its clot reaching zero
  leak. A fully transected artery spasms and retracts and bleeds less than one cut at
  the side, which retraction only widens (JAMA Surg 1968) — no series gives the ratio,
  so every opened vessel is one wound. Nor is a shorter clot time for an organ given
  anything but the vessel's: the literature says shorter, never by how much. The
  hypothermia and acidosis of the lethal triad are beyond a raid's time scale, and the
  pressure inside the skull remains a drain (see Flow).
- **A body that knows how wide it is being pushed.** The BABT body chains are the
  15 cm impactor's: their wall mass and stiffness are those under a pendulum
  face of 177 cm². A hard plate translating into the chest pushes over its whole
  face, several times that, and is read on the pendulum's face, because no
  published chain carries an area; the contact area only picks the pad's crush
  law and the footprint coupling `κ`. A woven panel's cone, a few centimetres
  wide, is not read on that face at all but in the standard's clay witness
  (BABT, two bodies) — a witness, not a body: the clay's yield pressure stands
  in for tissue that is viscous and regional, and the injury it predicts is the
  standard's correlation of crater depth with field and goat outcomes, not a
  mechanics of the ribs or the liver behind the crater. Between the two there is
  no body of intermediate width: a small hard plate is the chain's, a cone the
  witness's.
- **A product-validated mechanical replacement for BABT injury.** Extended BABT
  is the default reduced mechanical calculation with explicit applicability limits;
  Simple remains available and retains the established 2/40 HP plateaus. Full
  brittle crushing, delamination, propagating fabric deformation, real carrier
  support and a calibrated regional injury mapping remain outside Extended's
  verified scope. Unsupported torso/abdomen inputs use a labeled, energy-bounded
  estimate or retain the exact established stopped-round result instead of being
  presented as a complete mechanical solution; see [BABT.md](BABT.md).

- **The survivability overrides are not part of the model at all.** Four switches
  let a player be harder to kill than the physics says: a floor of 1 HP under their
  own head and thorax, a multiplier on the chance a hit on them starts a bleeding,
  a multiplier on the chance a bullet breaks one of their bones, and their own
  critical organ damage — the lethal zones, the brain and the cord included —
  turned off (config section 7, "Player Survivability"), plus arms and legs removed as a route to death for everyone
  (section 3, since it changes bots too). Nothing here is derived from
  anything, and none of it is on by default — the defaults leave every formula
  below untouched. They exist because wanting to survive a raid is a
  legitimate thing to want, and the honest way to give it is a labelled switch
  rather than wound constants quietly tuned until the numbers feel kind. Everything
  else in this document describes what happens with all four at their defaults.

- **What gas ports do to a barrel.** A ported barrel bleeds propellant gas to
  bring the round below the speed of sound, which is not a length effect and is
  not derived here: the two such items in the game carry one measured figure each
  from the reference book, and a ported barrel nobody has written an entry for
  keeps whatever modifier it shipped with. The same goes for a part carrying a
  velocity modifier that the item database does not identify as a barrel, a
  device, or anything else — it is left alone and reported rather than clamped on
  a guess.
- **Organ shape.** The zones are shares of BSG's colliders: boxes cut along the
  three axes of a box, a strip of a skin, the core of a capsule — no ellipsoids, no
  curved organ surfaces. They sit where the surface anatomy puts them (Organs, the
  zones), but an organ is only as true as a box can make it: the heart is a
  rectangular block of about a litre, the aorta a straight bar, the spleen a brick.
- **Damage below one point.** A wound or a behind-armour blow of less than the
  threshold (`Minimum hit damage`, 1 HP) deals nothing: the game's health unit is the
  resolution, and what falls below it is dropped rather than accumulated, so many
  sub-point blows on one part never add up to a point.
- **Where a non-CNS hit was in how long it leaves.** The damage lag's cap depends on
  the projectile's energy alone: a hit to the arm and a hit to the lung of the same
  round draw from the same cap. Only the critical zones are distinguished, and they
  do not lag at all. The energy anchors themselves are a calibration by judgement,
  not a published curve.
- **The order damage lags in.** Each hit's delay is drawn on its own, so a later,
  harder hit can land before an earlier one and leave nothing for it to take. The
  draw is kept as it is — the order of being felt is not the order of being hit —
  and the ledger posts each hit at the moment its health landed.
- **The push of a corpse.** A death at the moment of a hit keeps the game's own
  corpse impulse, a fixed force scaled by the round's penetration, not the round's
  momentum; only a death the damage lag delivers is left without one.
- **A paralysed bot crawling.** A paralysed player drags himself along on the arms;
  a paralysed bot lies where he fell and fights from there. The game's AI has no
  movement while prone — its prone command begins by stopping the mover — so there
  is nothing to slow down to a crawl.
- **A wounded bot's mind.** The plans are a fixed order of rules over the bot's
  state, and its fear is one number with hand-set increments and floors — a running
  memory of how dangerous the last minute was, not a model of fear: nothing
  published gives a curve for it, and the thresholds were set by what should cross
  them. A medic treats one comrade at a time and only the bleeding, not health or
  bones; it crouches by him but the game has no animation for treating another. The
  crawl under a sniper is the game's own crawl action, never used by its PMCs and
  scavs before. Time to death is linear in the present rate where the true flow
  falls off with pressure — the pessimistic reading, on purpose. A bot that reaches
  an exit is taken off the map as the game's own bots are, not extracted with its
  loot.
- **A grenade cooked in the hand.** The game starts a grenade's fuse at the throw,
  so a grenade held ready is a pin out with the lever down; dropped by a dying
  hand it runs its full fuse from that moment. A grenade in a pouch is never armed
  and nothing makes one go off.
- **The kidneys.** Retroperitoneal at T12–L3, in the back 30% of the abdomen beside
  the spine. Not a zone: what a kidney wound costs in a firefight is the bleeding,
  and the regional vessel density of the torso already carries it.
- **The carotid arteries.** The front of the neck is already junctional in the
  bleeding term, which gives it a high chance of an arterial bleed; a carotid zone
  (two cores beside the trachea) waits for raid evidence that the neck bleeds too
  rarely.
- **Inner organs that are not on the table.** The pancreas, the bowel,
  the great veins outside the liver and the mediastinum are ordinary tissue to the
  zones: they bleed by the regional term and wound by the channel, no more.
- **A panel's own surface.** A panel decided behind a plate (Hitbox anatomy,
  rule 6) is read at the plate's angle of incidence — the panel is taken to lie
  against the plate — and its wear spots are recorded on the flesh collider it is
  named on, where its own direct hits land. Its durability loss is written outside
  the engine's armour call and so does not appear in the hit ledger's armour
  column for that hit.
- **What the impact spot does not resolve.** The plate does not rotate about its
  support under an off-centre blow (the modal factor covers how much of the bulge
  mode is excited, not a rocking plate); the stress wave and the early contact
  phase are still an instantaneous impulse; the body-contact footprint is
  prescribed from the bulge radius and the pad's spread angle, not solved as a
  pressure field; the pad's crush law and the AIS anchors are engineering
  estimates with sources, not measurements of the products in the game; the
  plate's footprint is read as the collider box the engine stops the round with,
  which is twice the real plate's area.
- **A measured bullet length for most cartridges.** The reference book carries one
  where somebody published it, and it wins wherever it exists; everything else
  falls back on mass over calibre at a single lead-ish density, which is right to
  a fraction of a millimetre for a lead-cored bullet and up to a third short for a
  light steel-cored one. Coverage is partial on purpose: a density derived from
  the core fractions would be a guess resting on a guess, since for most rounds
  those fractions are themselves inferred. See [Bullet length](#bullet-length).
- **The length of a deformed projectile.** A published length is the length of the
  intact bullet and does not change when a barrier strips its jacket or upsets it.
- **A neck length per cartridge.** Where a bullet turns is modelled, but the
  median it is drawn about is one constant in calibres for every round. Published
  gelatin necks run from about twelve calibres to over thirty, and closing that
  needs a measured neck per cartridge that no template carries.
- **Bone geometry.** Bone is a probability per collider scaled by energy, not a
  skeleton.
- **A separate deposit for the flesh behind a pierced plate.** The engine spawns
  the post-plate projectile two millimetres behind the plate's face, in the gap
  between plate and body, and it meets the flesh collider on its front face as an
  ordinary hit. The wound model has already priced the whole chord from the flesh
  entry into the plate hit's own damage — which vanilla zeroes for a pierced
  plate collider and the mod restores after the vanilla armour call — so that
  next hit is a continuation (Hitbox anatomy, rule 5) and deposits nothing:
  applying it too would count the same tissue twice. Hits that do arrive on a
  back face — exits — are discarded by the engine itself (`ApplyHit` forwards
  forward hits only), and every such discard above 1 HP on a live, non-blacked
  part is called out in the event log with a `!` line, so the bookkeeping is
  visible rather than assumed.
- **How many fragments a bullet breaks into.** The engine draws that count, and the
  mass split needs it one call before the count becomes visible — the list of
  fragments is still growing while they are being created. The draw is therefore
  asked a second time, of the engine's own function with the engine's own arguments,
  which is exact as long as the engine keeps drawing it that way and silently wrong
  if it ever stops. Rather than assume, the prediction is compared against the true
  count where that count finally exists, and a disagreement is written to the log:
  the assumption is made falsifiable instead of being made safe.
- **Ricochet angles** beyond the floor on the cosine term; vanilla handles the
  bounce itself. The secant law the floor sits on is verified to 45° and
  extrapolated from there — see "The ballistic limit" — and no published series
  we could find reaches 60°, where a hard core stops perforating and starts
  glancing off.
- **Obliquity for a fibre pack.** The path lengthens by `1/cos θ` there too, so
  the pack gains `√sec θ`, and nothing measures it. Textile armour is reported to
  behave differently in kind from plate at angle — the projectile can push fibres
  aside instead of loading them — so this is an assumption inherited from the
  plate case rather than a result. What would close it: one soft package shot at
  0°, 30° and 45° with the same fragment.
- **A fibre law that saturates with thickness.** Fibre work is linear in thickness,
  which the woven aramid ladder bears out and the laminate one does not: past about
  5 mm the laminate's measured limit grows more slowly than the law, and the model
  reads it 20–28% high there. The constant cannot follow it down without putting
  certified plates under their own test velocity, so it stays on the certificates
  and the miss is recorded (see "The fibre mode"). What would close it: a thickness
  law that fits both the fragment ladders and the bullet-rated plates.
- **Fibre that is cut rather than stretched.** Above some impact velocity a fibre
  fails in shear before the pack can take up the strain, which is why polyethylene
  that holds M80 can lose to M193 at 990 m/s. The fibre work here has no velocity in
  it, so the model reads those two rounds almost level, M193 about 1% easier. What
  would close it: a V50 series for one polyethylene plate against bullets of one
  calibre over a range of velocities.
- **Confined flow in thick soft steel.** A ductile plate that flows rather than plugs
  is priced by one hole-growth constant, and past a thickness of about 2.6 calibres
  the flow is confined and costs more: mild steel at 20–25 mm reads 11–14% under its
  published limits. No wearable plate flows, and none is that thick. What would close
  it: a confinement term with data behind it.
- **Ceramic telling a lead core from a hardened one.** The phenomenon is real —
  alumina shatters a lead bullet and loses to a 60 HRC core — but at 1500 HV a
  ceramic outranks every core in the game, so the hardness ratio pinned to its
  ceiling for all of them and had become a flat 2.5× on the strength: a constant
  wearing physics' clothes, unable to distinguish the cores it existed to
  distinguish. It is removed rather than kept decorative. What would bring it
  back: one ceramic tile shot against cores of two hardnesses (a lead-cored ball
  and an AP of the same calibre), giving the two points the exponent needs.
- **The shatter gap.** A brittle core's fracture is a shock phenomenon and real
  carbide cores survive slow impacts that would shatter them at speed — so a
  correctly modelled 7N24 would have a band of velocities where it pierces a
  plate that stops it when it arrives faster. The shatter decision here is
  velocity-blind on purpose: below the rigid-branch limit both readings block,
  so the gap cannot show inside the game's velocity range, and a threshold
  velocity would be a number with no measurement behind it. What would close
  it: a V50 series for a WC-cored round against one hard steel plate, fired
  from below the shatter threshold to above it.
- **The dead-core factor's shape.** Above the deform threshold the factor grows
  as one shallow power of the hardness ratio with one floor, because four
  passport statements are all the corpus says about it — enough to pin a window,
  not a form. The experiment that would draw the curve exists and is unread:
  Anderson, Hohler, Walker & Stilp 1999, seventeen penetrator hardnesses against
  one target.
- **A cartridge with no prototype.** The 7.62x39 MAI AP is not in the Russian
  ammunition literature, on the forums, or in the patent record: it appears to be the
  game's own invention, so the usual anchor — measure the real thing — does not
  exist. What it is modelled on instead is the game's own description of its
  construction, a sabot carrying a tungsten carbide penetrator, which fixes the
  hardness against material this book already carries and the mass against the
  calibre's energy. Its **core geometry stays inferred** from where its penetration
  sits above its energy density, because nothing anywhere states the penetrator's
  diameter, and a number invented for it would decide how it fights every plate in
  the game. What would close it: a published section drawing.
- **Sewn versus consolidated backing.** The fibre panel behind a plate's face is
  modelled at laminate packing; a stitched package behind a Russian plate is
  looser than that. The book's backing thicknesses were derived from areal
  density at laminate density, so the arithmetic is self-consistent, but a
  measured package density per product would replace an assumption with a fact.
- **Ground, still.** Stone, asphalt, soil and gravel remain barriers nothing gets
  through. Concrete no longer is (see "Concrete, brick, and the free rear face"),
  but these four are surfaces rather than objects: a road, a bank, a floor of
  rubble. The probe finds no far face on them, so there is no thickness for a depth
  law to be compared against, and inventing one per map would be a worse answer than
  none. What is lost is the shot that skips off a kerb and out the other side.
- **Brick that is not called brick.** Brick is modelled as its own material, but the
  game has no material for it: it is selected off the scene object's name, so a
  brick wall a level author named something else is priced as concrete. That is the
  designed failure — the rule only ever adds a material and never takes the preset
  away — but it does mean the split is as complete as BSG's naming is, and no more.
  What would close it: a real second `MaterialType`.
- **A vehicle as one thickness.** Everything the taxonomy calls a vehicle skin is the
  same 3 mm flank, which is a car door averaged over a car: the engine block, the
  wheels, the seats, the B-pillar and the transmission tunnel are all missing, and a
  round crossing the bonnet meets exactly what a round crossing the rear door does.
  The colliders offer no way to tell those apart — a car is usually one or two boxes
  spanning the whole vehicle — so the alternative is not a better model but a
  per-prop table of guesses. Cover behind a car is therefore uniformly weaker than
  cover behind a real one, in the places where real ones are strong.
- **A door leaf that the map calls nothing at all.** A leaf is recognised by BSG's
  `DOORS` grouping node or by a name the book knows, so a leaf that has neither is
  charged as plain material. It is the same designed failure as the brick rule — the
  scene may add information and never take it away — and the same limit: as complete
  as the naming is, and no more.
- **Colliders that describe the same panel twice.** A wicket door cut into a gate is
  a hole in one sheet, but the scene carries it as a second collider nested inside
  the first, and a shot through it is charged for both. Nothing in the geometry says
  which of two overlapping boxes is the hole and which is the plate; the model
  therefore prices the panels so that the doubled crossing lands where a single one
  should, rather than trying to detect the nesting. That leaves the arithmetic right
  where it was measured and wrong wherever a map nests three.
- **What a ricochet does to the projectile.** A bullet that bounces off concrete
  is badly deformed, and the model does not say so: the bounce changes speed and
  direction and nothing else. Penetration has an energy budget to price the
  deformation against — how much of its speed the barrier took — and a bounce
  does not, so crediting one would mean inventing a third set of constants for
  the occasion. What would close it: recovered-projectile mass and deformation
  against incidence angle, which the ricochet literature reports qualitatively
  and rarely tabulates.
- **A deformed bullet getting wider.** `ArmorExit` shrinks a calibre when a
  barrier strips a jacket and never grows one when a core mushrooms, so a
  flattened bullet carries a larger deformable fraction at its original
  diameter. The wound model reads that fraction and widens the channel from it,
  so the effect is not lost — but the projectile's stated calibre is now an
  understatement, and it is the same understatement the plate path has always
  had.
- **The price of a hole not scaling with calibre.** Glass and the other
  "through for a price" materials charge one flat energy figure, so a fragment
  and a .50 pay the same for the same pane. For a sheet that fractures out rather
  than being crushed through that is close to right, and it is why the mechanism
  is only used where the price is small or symbolic.
- **A soft bullet coming apart against thick steel.** Fragmentation against an
  obstacle is now decided by the core's fate rather than by a roll, and the fate
  has two deaths where reality has three: rigid, mushroomed, shattered. A lead
  rifle bullet against 6 mm of plate really does leave as pieces, and the model
  says "badly deformed and lighter" instead — the energy bookkeeping is right, the
  number of objects leaving is not. Closing it needs a break-up criterion for
  ductile cores, which is a different measurement from the Taylor one already used.
- **Which way a pallet is stacked.** Packed cargo (see "Packed media: a carrier and
  its contents") draws its packages along the path and nothing else: the layers are
  isotropic, so the stack does not know where its top is and a shot along the boxes
  meets the same statistics as a shot across them. A real pallet is banded and
  layered, and the two directions are genuinely different geometry. Closing it needs
  the impact direction against the prop's own axes, which the collider does offer —
  but every layer of resolution above this one has cost a table of per-prop guesses,
  and a stack orientation would be another. What is kept instead is the part that is
  geometry rather than authoring: a longer path meets more cargo.
- **An IBC tote is assumed empty.** The census puts `eurocube*` on `Plastic` for the
  tank and `MetalThin` for the cage, which is already the empty reading, and a full
  one is a metre of water. Deciding empty-or-full on the first hit and remembering it
  for the raid is the right answer and is **future work**: it needs per-collider
  memory (a `ConditionalWeakTable`, as the armour hit record uses), which is a
  mechanism rather than a constant, and it would be the first thing in this module
  that is not a pure function of the shot.
- **Secondary debris a wall throws.** Concrete spall is not modelled at all, and
  neither is progressive destruction — a wall that has been shot a hundred times is
  exactly as strong as a new one, unlike a plate, which wears.
- **What a bullet's construction does to a ricochet.** The bounce is decided by
  angle, speed and surface; a hardened core and a lead round nose leave the same
  way. The real difference is that the hard one is more likely to break up on a
  hard surface instead of coming off it, and nothing in the forensic tables we
  could find puts a number on that per core material.
- **Yaw inside a single bulk barrier.** Serial barriers now destabilise a
  projectile (see "Yaw, and why the second wall costs more than the first"), but a
  crossing is still resolved at the yaw the projectile arrived with: a flechette in
  20 mm of pine is priced nose-on for the whole 20 mm, when in reality it starts
  turning inside. Closing it needs a neck length in the barrier, the way the wound
  channel has one — a distance before the turn rather than a per-crossing
  increment — and there is no published neck for wood or sheet steel to pin it on.
- **Yaw does not shorten the wound channel's neck.** A bullet that comes out of a
  wall half sideways would, in flesh, turn much earlier than one that arrives
  point-first, and the mod carries exactly the number that would say so. The border
  is drawn deliberately: the client's channel formulas must match the server's baked
  ones, and the server prices a cartridge with no idea what the bullet crossed on
  the way. Barrier yaw therefore stops at the flesh — it costs the projectile speed
  and mass on the way in, and the wound it then makes is the wound that state
  deserves.
- **The `_MedPen`/`_HiPen` suffix convention** on cloth is now read as the density
  flag it plainly is (bare `Fabric_MedPen`/`_HiPen` colliders route to the padding
  material; named sandbags route to sand first). On the metal and wood materials
  the same suffixes mirror the PenetrationLevel ladder the book already prices, so
  nothing further hangs on them.
- **The `Tyre` preset** turned out to sit on two dirty pickup hulls and a baggage
  cart's wheel — the name rules now send the hull to sheet metal and the wheel to
  rubber. Any new carrier that ever appears stays vanilla until identified.

## Sources

- **ATLS (Advanced Trauma Life Support)**, American College of Surgeons — the four
  classes of hemorrhagic shock and their symptom progression.
- **Guyton & Hall**, *Textbook of Medical Physiology*, 12th ed., ch. 24 (circulatory
  shock: fig. 24-1, the reflexes, the 45 mmHg line, irreversibility) and ch. 36
  (hemostasis: spasm, the clot in 15–20 s or 1–2 min). **Magder**, *Crit Care* 2016
  (20:271) and 2022 (26:150) — the stressed volume, 30% at rest, and venous return.
  **Pulse Physiology Engine**, hemorrhage methodology — the pressure held to ~20%, the
  wound as a resistance. Basis of the circulation.
- **Kheirabadi et al.**, *J Vasc Surg* 2009, and the NAMRU-SA groin-puncture protocols —
  6 mm femoral puncture in swine, 15.4 ml/kg in 45 s: the open vessel gain.
  **Acheson et al.**, *J Trauma* 2005 — lethal extremity arterial hemorrhage, controls
  38 ± 25 min. **Holcomb et al.**, *J Trauma* 1999 and the closed-abdomen models of
  *J Surg Res* 2012/2014 — the liver's and the iliac's untreated rates and times.
- **Bickell et al.**, aortotomy in swine and *NEJM* 1994 (331:1105); **Stern et al.**,
  *Acad Emerg Med* 1995 — the clot at low pressure and its tearing at 80 mmHg.
  **Ivy bleeding time**, *Thromb Haemost* 1990 (63:371) — 3.8 (1.0–6.5) min.
- **Dunham et al.**, *Crit Care Med* 1991 (19:231) and **Rixen & Siegel**, *Crit Care*
  2005 (9:441) — the oxygen debt and its LD50. **Brohi et al.**, *Ann Surg* 2007 /
  *J Trauma* 2008 — acute traumatic coagulopathy. **Rossen et al.** 1943 — loss of
  consciousness after the cerebral flow stops.
- **Gordon et al.**, *2012 Anthropometric Survey of U.S. Army Personnel* (ANSUR II,
  NATICK/TR-15/007), public data — the body mass, 85.5 kg mean of 4 082 men.
- **DiMaio**, *Gunshot Wounds: Practical Aspects of Firearms, Ballistics, and
  Forensic Techniques* — physical activity after fatal wounds: seconds of
  purposeful action after a wound of the heart, none only after a wound of the
  brain or the upper cord. Basis of the stopping-power latency.
- **Gray's Anatomy** (41st ed.) and **Netter**, *Atlas of Human Anatomy* — surface
  projections of the heart, the great vessels, the liver, the spleen and the femoral
  triangle and adductor canal, which place the organ zones.
- **Fackler**, wound ballistics — permanent versus temporary cavity, and the
  velocity boundary above which stretch becomes destructive.
- **Sturdivan, Viano & Champion**, *Journal of Trauma* (2004) — the Blunt Criterion
  and injury-risk curves for blunt ballistic chest impact; validated in blunt
  impact research at **Wayne State University** (Bir, Viano).
- **Lobdell, Kroell, Schneider, Hering & Nahum**, *Impact Response of the Human
  Thorax* (1973, DOI 10.1007/978-1-4757-1502-6_11) — the lumped thorax chain
  (skin, sternal mass, bilinear ribcage spring, compression/extension damper,
  Maxwell branch, torso mass) the BABT body is; its parameters as reproduced in
  the DOT AATD reports.
- **Melvin et al.**, *AATD System Technical Characteristics* (1988) and
  **Schneider, King & Beebe**, *Design Requirements and Specifications:
  Thorax-Abdomen Development Task*, DOT HS 807 511 (1989) — the Kroell thoracic
  corridors (23.4 kg disc at 4.3, 6.7 and 10 m/s) and the idealized abdominal
  impact response (10 kg bar at 4.3, 6.7 and 12 m/s) the BABT body chains are
  driven with, and the abdominal plateau and stiffening the abdomen chain was
  reduced from.
- **Viano, Lau, Asbury, King & Begeman**, *Biomechanics of the human chest,
  abdomen, and pelvis in lateral impact*, Accident Analysis & Prevention 21
  (1989) — the abdominal tolerances at a 25 % chance of AIS 4+: VC 1.98 m/s,
  compression 43.7 %, force 6.73 kN.
- **NIJ Standard-0101.06**, *Ballistic Resistance of Body Armor* (2008), §7.3 —
  the backface-signature witness (Roma Plastilina No. 1) and its calibration drop:
  a 1 kg, 44.5 mm sphere from 2 m leaves 19 ± 2 mm; the 44 mm limit. The witness's
  yield pressure is derived from the drop.
- **Hanlon & Gillich**, *Origin of the 44-mm Behind-Armor Blunt Trauma Standard*,
  Military Medicine 177(3) (2012), DOI 10.7205/MILMED-D-11-00303 — how the clay and
  the 44 mm limit were drawn from Prather's 1970s goat series (a few per cent of
  lethality at 44 mm, no deaths from backface effects at that depth).
- *Behind Armor Blunt Trauma: Recreation of Field Cases for the Assessment of
  Backface Signature Testing*, 30th International Symposium on Ballistics (2017) —
  47 recreated field cases: bruising at 29.2 ± 12.4 mm, more severe injuries at
  43.6 ± 27.3 mm; the two depths the witness's AIS is read between.
- **Bir**, Wayne State University — thoracic response to less-lethal kinetic
  impacts: the energy band where transient respiratory disruption begins in
  volunteers, the anchor of the winded onset.
- **Clinical literature on behind-armor blunt trauma** in military medicine, with
  the backface-deformation limits used in armor certification.
- **GOST body-armor protection classes** and their certification test cartridges.
- **Kośla, Kubiak, Łandwijt, Urbaniak & Kucharska-Jastrzabek**, *Materials* 15(6)
  2314 (2022) — V50 against the STANAG 2920 .22 FSP for ten para-aramid packages,
  by areal density and thickness: the fibre mode's ladder.
- **Forrestal, Børvik, Warren & Chen**, *Experimental Mechanics* 54: 471–481
  (2014) — 6082-T651 against the 7.62 APM2 at 0°, 15°, 30° and 45°, bullets and
  bare cores: the obliquity law and the jacket's contribution to it.
- **Ryan, Nguyen, Gallardy, Cimpoeru et al.**, REL ballistic-limit database
  (*Defence Technology* 2023; Mendeley `10.17632/4f92y6jzzh.2`, CC BY 4.0) — 1084
  measured V50s in aluminium, titanium and steel, including the 0°/30° pairs the
  material-independence of the obliquity term is checked against.
- **Hatcher**, *Hatcher's Notebook* — penetration of small-arms bullets in
  seasoned white pine, the ladder the bulk-medium law is checked against.
- **Poncelet**, and the cavity-expansion literature after it — the two-term
  resistance law (static strength plus inertial drag) and the three-to-five-times
  confinement factor on the static term.
- **Forrestal & Altman**, *An empirical equation for penetration depth of
  ogive-nose projectiles into concrete targets*, and **Forrestal, Frew, Hanchak &
  Brar**, *Penetration of grout and concrete targets with ogive-nose steel
  projectiles*, *Int. J. Impact Engineering* (1994-96) — concrete's resistance as
  `S·f'c` with `S = 82.6·f'c^(−0.544)`, fitted across 14, 35 and 97 MPa targets and
  250-800 m/s.
- **NDRC penetration formulae** for concrete — the perforation limit standing above
  the semi-infinite penetration depth because the free rear face scabs.
- Published small-arms tests against ultra-high-performance concrete — the 55 mm a
  7.62 ball leaves in a 120 mm slab, the check the concrete strength is validated
  against rather than fitted to.
- **Haag & Haag**, *Shooting Incident Reconstruction* — critical ricochet angles
  and velocity retention off concrete, asphalt and sheet metal, and the departure
  angle being smaller than the angle of incidence.
- **Kneubuehl**, ricochet and terminal ballistics — the critical angle off water
  and its velocity dependence, and barrier penetration tables.
- **Ordnance gelatin test data** (10% tissue simulant) for penetration depth.
- **Open-source prototype specifications** for shell loads, pellet counts, grenade
  fragment mass and velocity, and explosive charge weights; plus the cube-root
  scaling law for blast.
