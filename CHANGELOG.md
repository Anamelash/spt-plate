# P.L.A.T.E. — Changes vs vanilla

P.L.A.T.E. (Penetration, Lethality, Armor & Trauma Engine) replaces the abstract
damage numbers of the base game with an attempt to reproduce a real physical
model of terminal ballistics, armor, the cover in between, and blood loss. Below
is an exhaustive list of what behaves differently from vanilla and the reasoning
behind it. Each section ends with the published work the model rests on, and the
sources are collected under [References](#references) at the end.

The derivations themselves — formulas, constants and calibration anchors — are in
[docs/MODEL.md](docs/MODEL.md).

## Damage: computed at the moment of impact, not taken from a table

**Vanilla:** every round carries a fixed damage number; damage falls off
linearly with speed and can never drop below a hard floor; the hit zone applies
a static multiplier.

**PLATE:** damage is calculated at the instant a projectile strikes flesh, from
its physical state — mass, caliber, actual impact velocity, bullet construction
(solid AP vs expanding) — and from the actual path the projectile takes through
the body part. The model builds a wound channel (crushed tissue along the
penetration depth) plus a temporary stretch cavity that only becomes damaging at
rifle velocities, and the total can never exceed the kinetic energy the
projectile actually brought in. Consequences you will feel:

- **Distance and barrel length genuinely matter.** A small-caliber rifle round
  that arrives slow has lost its violent cavitation and behaves like an ice
  pick. Heavy subsonic pistol rounds, by contrast, keep almost all of their
  effect at range.
- **Grazing hits are scratches.** The path through the body is computed from
  the hit angle and the body geometry: a bullet clipping the edge of a limb
  deposits almost nothing and flies on.
- **Vital zones are honest.** Brain and neck hits are dramatically more
  damaging than muscle; a jaw hit is grave but survivable. The organs a hit can
  reach lie within the part it struck: a round that grazes an arm and carries on
  into the chest tests the chest's organs as a chest hit, not from the arm — a
  channel run on past the arm used to find the spine from a 25 mm graze.
- **A blacked-out limb is wrecked, not missing.** The base game treats a limb at
  zero as gone: it will not put a fracture in one, whatever hits it. PLATE reads it
  as a limb that has stopped working while still being attached to you, so it keeps
  bleeding and keeps breaking — and breaks *more* easily than a sound one, because
  the bone has already been struck and the tissue that brace it is gone. A limb
  still above zero is handled by the game's own rules, unchanged.
- **A bot with a broken leg stays on the ground.** It used to stand up the instant
  anything asked it to — a route, a patrol, a turn, or simply being shot at — and go
  down again a step later, which read as slapstick rather than injury. Now it stays
  down and fights from there — lying still, because the game's prone command stops a
  bot where he is and its AI has no notion of moving while down. It is still let up
  for the one thing worth standing for, throwing a grenade, and a splint lifts the
  whole thing. Toggleable.
- **A surgical kit sets the bone it operates around.** Repairing a limb clears its
  bleedings (already the case) and now also its fracture — the base game leaves the
  break standing in a limb it has just rebuilt. A splint remains the cheap answer
  for a limb that is still standing. Toggleable.
- **Bones matter.** A limb hit can stop a bullet in the bone — with a fracture
  and full energy transfer — or punch through and continue into the torso.
- **Over-penetration is an energy balance.** A bullet exits a body part with
  the velocity physics leaves it, and whatever it hits next receives damage
  computed from that remaining velocity. Nothing is zeroed out by game-logic
  quirks (vanilla's occasional "no damage" pass-through cases are fixed).
- **What a body took out of a bullet stays taken out, all the way to the next
  target.** The game plans a projectile's entire flight the instant it is born, so
  a speed written onto it afterwards lasted until its first tick and no longer. At
  contact range the loss showed anyway; across a room it did not, and a round that
  had crossed one man reached the one behind him having paid nothing for the first.
  The exit speed is now part of how the projectile is created. A through-and-through
  is weak at the far end the way it always should have been, and the same applies to
  anything that crosses cover. Fragments are born with their own mass and calibre
  too, so the game's own drag finally slows a fragment like a fragment rather than
  like the bullet it came off.
- **Every bullet is its own bullet.** The engine recycles the objects it fires, and
  a recycled one used to arrive still carrying the last round's draw: where it
  turns, what tissue it crosses, and which organs it had already been through. A hit
  on a heart could therefore be read as the same shot reaching the same organ twice
  and quietly deliver nothing. Cleared at birth now.
- **Bullet fragmentation splits the bullet's mass.** Each fragment continues as
  its own small projectile; fragments that cannot exit the current body part
  deposit their energy there. No bonus damage appears out of thin air.
- **Whether a bullet fragments is derived, not read from the card.** The vanilla
  `FragmentationChance` field takes no part in the wound formulas any more: a
  bullet breaks up where it turns broadside, if it is still faster there than a
  thin jacket can bear (600–700 m/s published band), and only its deformable
  share breaks — a hard core never does. M193 and M855 fragment at their speeds,
  7.62×39 PS, monoliths and pistol rounds do not, with no per-cartridge opinion
  involved.
- The damage and penetration numbers on item cards remain as reference — the
  actual result is always computed from physics at impact. The card value is one
  defined test (a perpendicular centre-chest hit at muzzle velocity, 250 mm of
  tissue) and exists to rank cartridges against each other; a raid hit routinely
  lands anywhere from a small fraction of it (graze, extremity) to half again
  above it (long oblique torso chord), and that spread is the model working as
  designed, not an error. See MODEL.md, "What the number on the card means".
- **Armour wear is probabilistic, not a smooth discount.** A worn plate is
  intact where nothing hit it and broken where something did: the chance a hit
  finds a damaged spot equals the missing durability, and a found spot loses
  thickness by a per-material law — a ceramic tile struck twice in the same
  place is rubble (15% left), hard steel keeps 75%, an aramid pack barely
  notices (99%). Repeat hits into remembered impact points are resolved by
  geometry, no dice. On composite plates the face and the backing wear each by
  their own law.
- **The damage scale is anchored to research, not to vanilla.** The two wound
  constants used to be tuned so two reference cartridges landed near their
  vanilla damage; they are now set from the combat-mortality figure of ~2.3
  rifle hits to the torso to incapacitation (~37 HP a hit). Crush damage roughly
  doubles per unit of cavity and stretch damage falls to about a third per
  joule, so heavy slow bullets gain relative to light fast ones and pistol
  calibres close some of the gap to rifles. Expect every damage number to move.

*What this is based on:* the standard quadratic drag law — a projectile slowing
down in tissue loses velocity exponentially, so how deep it reaches is driven by
its sectional density rather than by raw energy. The depth curve is calibrated
against published ordnance-gelatin penetration data, the same 10% gelatin block
that laboratory and field test series use as a tissue simulant. The split into a
permanent crush cavity plus a temporary stretch cavity, and the fact that stretch
only turns destructive once impact velocity crosses the classic high-velocity
wound boundary, come from Fackler's wound-ballistics work: elastic tissue
survives being stretched slowly, so a slow heavy bullet cuts while a fast light
one tears.

## Anatomy: where the bullet went, not just which limb

**Vanilla:** a body part is a bucket of hit points with a flat multiplier. Every
chest hit is the same chest hit, and how badly a wound bleeds is a number
attached to the cartridge — the same round bleeds identically through a thigh and
through the middle of a chest.

**PLATE:** the hitboxes the game already has are read as anatomy, and the organs
sit inside them where an anatomy atlas puts them: the heart behind the sternum and
left of the midline, the aorta down the front of the spine, the liver under the
right ribs with its left lobe across the midline, the spleen high at the back of
the left flank, the iliac arteries low in the front of the pelvis, the femoral
artery down the inside of each thigh, the cord in the middle of the back. Which way
round a hitbox is gets worked out at the moment of the hit, so the liver stays on
the target's own right whichever way they are facing. Consequences you will feel:

- **Centre mass is genuinely worse than the edge of it.** A channel that runs
  deeper than halfway through the heart or across the cord kills — not by a
  scripted death, but by damage equal to what the body part had left, so the kill
  feed, the statistics and other mods see an ordinary hit.
- **A near miss still counts.** The stretch cavity of a rifle round can reach an
  organ the bullet itself missed, which raises the damage and can stop a heart or
  tear a liver loose. A pistol practically never does either — it has no cavity
  worth the name.
- **Some wounds cannot be bandaged.** An opened liver, spleen or aorta bleeds
  internally, and no bandage, tourniquet or hemostatic reaches it. That is a death
  in tens of seconds rather than instantly, which is where the casualty data puts
  most of it — the aorta fastest, the spleen over a few minutes.
- **The femoral artery is where it is.** A round through the inside of the upper
  thigh, or low through the front of the pelvis, opens the artery and the heavy
  bleed that follows is arterial; a round through the outside of the thigh does
  not. This used to be a 40% roll on any heavy bleed from the thigh or the pelvis.
- **A shot through the lower spine paralyses.** A round across the lumbar spine
  does not kill — the spinal cord ends above it — but it takes the legs: the target
  goes down at once and stays down for the rest of the raid, can only crawl, and
  neither sprints nor jumps. It shows in the health panel as an effect of its own,
  and nothing in the field lifts it. On for bots, off for you by default (Player
  Survivability). A paralysed bot lies where he fell and fights from there.
- **Bleeding is decided by what was cut.** How much of a plane the channel swept
  and what vessels run where it swept it, instead of a per-cartridge number. A
  clipped forearm and a crossed torso are no longer the same wound.
- **Rifle rounds tumble.** A long bullet enters point-first and goes broadside
  after a stretch of tissue, so it cuts a narrow channel and then a wide one. The
  same round is therefore a different wound in an arm and in a chest. Buckshot and
  fully expanded bullets do not tumble, and the model works that out from their
  shape rather than being told.
- **Two identical hits are not identical.** Where a bullet turns, what tissue it
  crossed and exactly where a person's organs sit all vary shot to shot — drawn
  once per shot, so a wound that passes through two body parts stays one wound.

*What this is based on:* the Abbreviated Injury Scale and the way Injury Severity
Score squares it — ordinal severities, so two moderate wounds must stay lighter
than one severe. Which injuries are unsurvivable comes from a combat autopsy
series of 4,596 deaths, which also measured the split between deaths at the
moment of wounding and deaths over the following minutes, and where on the body
the fatal bleeding came from. The cavity radius is anchored on published gelatin
profiles, and bullet length — which is what the channel widens to once the bullet
turns — is taken from a published drawing wherever somebody has measured one and
otherwise derived from mass and calibre, an inference that reproduces the measured
lengths of 7.62×51 M80 and 5.56×45 M855 to a tenth of a millimetre.

## Armor: a physical barrier, not a dice roll

**Vanilla:** armor class and durability feed a penetration-chance roll, and
penetrating hits lose a flat percentage of damage.

**PLATE:** a plate or soft panel is an obstacle with material properties, and
the projectile has to defeat it with specific energy:

- **A plate is a thickness of a material, not a class number.** Where the armor is
  modelled on something real — which is nearly all of it — whether a round gets
  through is decided by the speed at which that much of that material stops that
  particular core, and not by a rating. Every cartridge GOST R 50744-95 names is
  fired at a plate of its own class in the test suite and must be stopped, and at
  the plate one class down, where it must get through.
- **A class is what a construction earns, not a label it wears.** Game class
  `N` now means GOST `BrN`, with class 0 reserved for sub-Br1 fragment protection.
  Sewn aramid and pressed fibre shells both top out at Br2: forming the same fibres
  into a helmet does not conjure another ballistic rung. Published certificates
  and passports win over model names and vanilla labels in either direction, so a
  Level IIIA Crye AirFrame is no longer classed with construction helmets while a
  Zhuk carrier's built-in package remains Br1 regardless of which plates or skin
  are fitted to it.
- **Protection classes are anchored to the real GOST protection standard,** and
  are the fallback for armor nothing is known about. Class 6 is deliberately left
  empty for the standard's 12.7 mm AP threat. Ordinary hats, caps and bandanas have
  no protected zones and remain clothing rather than acquiring class 0 and a
  fictitious UHMWPE liner.
- **Hardness decides who wins — by deciding what happens to the core.** A
  quenched core arrives intact and the contest is between it and the plate's
  strength. A softer core is crushed on the face when the impact is fast enough —
  the same mild steel that punches titanium at pistol speed dies on it out of a
  rifle — and a crushed core loads the plate as a spread slug, not a punch. A
  carbide core is the third case: it does not flatten, it *cracks*, but only on a
  face hard enough to crack it — the 6B23's ultra-hard steel panel turns back the
  7N24's tungsten carbide exactly as its maker's certificate says, while the same
  round goes through titanium, which is too soft to break it. This is the
  difference between the two 7.62×39 loads and between the two 62-grain 5.56
  loads, and it is why 25 mm of polyethylene shrugs off a mild-steel-cored rifle
  round and is beaten by a small hard core carrying half the energy. Every branch
  of it is pinned by a published vest passport: the 6B3TM holds the mild PS its
  papers claim and is pierced by the SVD its papers admit, and the 6B23 stops all
  six rounds on its maker's schedule.
- **Materials behave like themselves.** Ceramic offers the highest threshold
  and grinds down even hard AP cores, but cracks in tiles — a follow-up hit
  into the same segment meets rubble. Armor steel is expensive to defeat and
  flattens soft bullets, but its damage zone is local: the "gong" takes dozens
  of hits. UHMWPE lets a penetrating bullet through nearly intact and is easier
  for sharp-nosed AP to slip through; aramid behaves similarly as soft armor.
  Titanium is viscous and bleeds off an exceptional amount of energy even when
  defeated.
- **Armor piercing comes from the core, not from a bonus.** A plate meets the
  hard core of a bullet, not its calibre. The tungsten-carbide core of an M993 is
  5.5 mm across in a 7.85 mm bullet, so it arrives at twice the energy density of
  the same energy spread over the full jacket — and that is the whole of its
  advantage, taken from the round's published construction. Rounds whose "steel
  core" is too soft to hold its shape against a plate get nothing: an M855 and an
  M855A1 are the same weight in the same case, and the difference between them is
  40 HRC against 58. The other half of the same sentence: a bullet that can deform
  flattens on the face of the panel before it has finished loading it, so a hollow
  point spreads its energy wider and does badly against armor whatever it carries.
- **A penetrating bullet pays for the hole, and leaves its jacket in it.** What
  goes on through is the core — lighter, narrower, and *harder* than the bullet
  was, because the deformable material was the part that stayed behind. An M855
  that defeats a plate arrives on the far side as 0.65 g of steel penetrator.
  Ceramic then grinds down what is left; aramid does not. There is no separate
  "mitigation percent".
- **Angle matters, and by a measured amount.** An oblique hit faces more material
  along its path, so a plate stops `1/cos θ` more velocity: 16% more at 30°, 41%
  more at 45°. That is not a guess — published trials that shot one plate at 0°,
  15°, 30° and 45° found 3%, 16% and 43%, and a dozen further pairs of plates —
  seven aluminium alloys and an ultra-hard steel at two thicknesses — put the 30°
  gain between 6% and 16%, which is the model's other claim about angle: the gain
  does not depend on what the plate is made of. Steep
  angles beyond that push the interaction toward ricochet mechanics.
- **Worn armor protects worse,** and durability loss itself is now driven by
  the energy the armor absorbed — but whether a hit is allowed to charge that
  price is the material's decision, because the published multi-hit record
  splits three ways. A steel or titanium plate does not wear at all unless the
  hit bites past half its thickness — and a bullet that flattened on the face
  bites far shallower than a hard core of the same speed, so soft lead never
  eats a steel plate from below the limit: real armour steel has taken repeated
  AP hits *on the same spot* without losing resistance, and the "gong" that
  shrugs off hundreds of rounds is now true in game. A fibre plate pays
  durability only when actually penetrated — polyethylene panels in published
  tests *gain* ballistic limit over an eight-shot series rather than losing
  it. Ceramic keeps paying for every stop with the energy it ate, which is
  exactly the certified budget: a ceramic plate is good for roughly 2–4
  full-power rifle stops, 5–10 intermediate, 10–20 pistol — the same windows
  ESAPI's three-shots-per-threat protocol and destructive tests put real
  plates in.
- **A lighter backpack does not make thinner plates.** A plate the mod has no
  product or class figures for takes its thickness from its own mass. Mods that ease
  carrying rescale the weight of every item, and a halved weight read at face value
  would be half the steel or ceramic. The mod reads how far the install has rescaled
  weights off one vanilla item whose weight is known (the Makarov pistol) and takes the
  plate's card weight back to its real mass first.
- **Armor hits still hurt.** The Simple BABT path uses the established Sturdivan
  Blunt Criterion approximation for a projectile the armor stopped:
  assumed energy through the panel produces pain, internal bleeding and winded
  breathing — spread over the panel area for steel and focused for soft armor.
  The default Extended path instead follows the resolved energy and momentum
  before and after every armor layer, drives a reduced armor/body response once,
  and can add blunt injury to both stopped and penetrating torso hits. Its
  construction and body inputs are explicitly provisional; unsupported cases use
  a bounded, labeled fallback rather than a fictional measured deformation.

*What this is based on:* protection classes are anchored to the GOST body-armor
standard — each class threshold is derived from the specific energy of the round
that class is certified against, which is why a class stops what it is rated to
stop and not a tier more. Material behavior follows documented armor engineering
rather than a per-item fudge factor: ceramic's high threshold paired with its
multi-hit fragility, steel's locality of damage, the ease with which a
sharp-nosed core slips through fibrous soft armor. Simple BABT uses the Blunt
Criterion of Sturdivan, Viano and Champion, whose published injury-risk curves
link impact energy, body mass, chest-wall thickness and impactor diameter to
chest-injury risk. Extended BABT instead closes an explicit energy-and-impulse
ledger and uses sourced but provisional reduced models of armor construction and
the thorax/abdomen. Neither path is a product-specific back-face-deformation test
or a clinically calibrated injury predictor; those limits are kept visible in
the model documentation.

## Environment: cover is a barrier, not a threshold

**Vanilla:** whether a bullet crosses a wall, a door or a sheet of tin is one
comparison — the round's penetration number against a number the level designer
put on the collider — followed by a coin flip weighted per material. A round that
wins pays *nothing*: the projectile spawned on the far side carries the parent's
full speed, its full damage and its full penetration. Cover is therefore
transparent to the rest of the game, and the same cartridge is as lethal through
a plank as it is in the open.

**PLATE:** an obstacle is a material and a thickness, settled by the same four
values that settle a plate or a body — mass, calibre, impact velocity,
construction. Whether it goes through, what it costs, what comes out the far
side and whether a shallow hit skips off are all computed rather than rolled.
What each material is, and how thick a thing made of it usually is, lives in
`obstacle-reference.jsonc` next to the plugin, in plain text with the reasoning
beside every number. It is its own module — on by default, switchable off to
vanilla on its own — and it needs nothing from the server half.

- **Crossing something costs speed, and the cost is still there at the far end
  of the room.** A round through a door arrives at whatever is behind it having
  paid for the door — slower, and therefore doing less when it lands, because
  everything else in the mod reads velocity at impact. Where the barrier stops
  it, it stops.
- **The thickness is the object you actually shot, not an average of its kind.**
  It is measured off the collider along the real line of flight, so an oblique hit
  is already paying for the longer path, and an electric motor is an electric motor
  where a locker door is a locker door — both are "thick metal" as far as the game
  is concerned. The book's per-material figure is the fallback for a graze or a
  shape the probe cannot resolve; the journal and the marker label say which of the
  two produced the number.
- **A drum is not six hundred millimetres of steel.** Sheet materials are read as
  a skin around air: a barrel, a plastic canister, a shipping container panel or a
  cabinet costs its wall going in and, where there was genuinely room inside for
  two walls, its wall coming out. Measuring those honestly and believing the
  measurement is what would make a fuel drum bulletproof. Timber, logs and closed
  crates go the other way and are taken at what they measure.
- **A door costs a door.** A leaf is recognised where the map says it is one, and
  what a leaf is depends on what it is made of: thin steel and plastic laminate into
  two skins over a frame, a wooden door is a fixed 50 mm of wood rather than the
  100–200 mm box its collider draws around the whole assembly, and a steel door is
  one 5 mm plate. Before that split, 1,716 ordinary entrance, interior and garage
  doors were being priced as the heaviest steel in the game. Blast doors in the
  bunkers are the exception and stay shut — nothing a rifle carries opens one.
- **What a collider is made of is read from what the map says, not only from the
  preset.** Level designers write the material into the object's own name, and
  about six thousand colliders in the shipped maps carry a name that disagrees with
  the material stamped on them — an entire shower block tagged as sheet metal, a
  thousand door frames tagged as thin wood. The map's own word wins, the scene's
  grouping (a vehicle node, a door node) is applied on top of it, and a short list
  of named objects settles the cases neither can. Every one of those layers can
  only ever *add* information: an object nobody named anything keeps the preset it
  always had, and so does any map or mod that names things its own way.
- **Cars are cover for exactly as long as a car is.** A vehicle flank is 3 mm —
  outer panel, inner panel and the window mechanism between them — and crossing
  the body pays both sides. A 9x19 meets roughly even odds on the near door across
  a pistol's useful range, arrives nearly spent if it gets through, and does not
  make the far side; a .45 does not make the near one; rifle ball crosses the whole
  car with two thirds of its speed. What is *not* modelled: every part of a vehicle
  is that same flank. The engine block, the wheels, the seats and the B-pillar are
  not there, because the colliders offer no way to find them — usually a car is one
  or two boxes spanning the whole vehicle. Cover behind a car is therefore uniformly
  weaker than cover behind a real one, in precisely the spots where a real one is
  strong.
- **Masonry behaves like masonry.** A single 115 mm course of brick stops a pistol
  round, is crossed by a hard-cored 5.45 and by a 7.62, and takes two courses to
  stop a .50. The same course in concrete keeps the 5.45 out; a 300 mm structural
  wall keeps everything out. Brick is lighter and weaker than concrete and is
  treated as its own material — the game has no material for it, so it is picked
  out by the level author's own naming, which means a brick wall somebody named
  something else is priced as concrete.
- **Wood is checked against Hatcher's pine.** Seasoned white pine takes a .22 LR
  four to six inches deep and a .30-06 twenty-seven to thirty, and four cartridges
  spanning a factor of six in energy land where his tables put them — off pine's
  own published strength and density, not off a curve bent to fit.
- **A pallet of boxes is a lottery.** Palletised cargo is a stack of near-empty
  cardboard with packed goods drawn along the path, so clipping a corner costs
  what a cardboard box costs, crossing the pallet is survivable but expensive, and
  a shot down its length usually is not survivable at all — and two rounds on the
  same line can genuinely disagree, one threading the voids and one finding three
  boxes of goods. The stack does not know which way it was stacked; a shot along
  the layers meets the same statistics as one across them.
- **The second wall costs more than the first.** A bullet leaving a barrier is
  tumbling, and a tumbling bullet presents several times its own frontal area to
  whatever it meets next: more drag, less depth, a much higher bar to clear. A
  5.45 that used to sail through twelve sheets of tin with 291 m/s still on the
  clock now dies on the sixth — three oil drums. The anchor is the keyholing
  forensic reconstructions find on targets shot through car doors.
- **A bullet through a barrier does not come out on the line it went in on.** A
  9x19 through a 45 mm pine door leaves about two degrees off, which is where the
  reconstruction literature puts it, and everything else is that number scaled by
  sectional density: heavy and slow goes straighter than light and fast. Speed by
  itself does not make a bullet wander — the physics says so unanimously — it makes
  it wander by killing the bullet, and a barrier that flattened a core throws what
  is left of it much further off line.
- **What comes out the far side is a changed projectile,** through the same code a
  plate uses, scaled by how hard the barrier had to work. Wood does not deform
  bullets at any speed a gun produces, which is why wood and water are the classic
  recovery media and the model reproduces it without being told. Steel does, and a
  hard core takes its jacket through a tin wall and leaves it in a steel one.
- **Ricochet is a property of the surface, not of the ammunition card.** Vanilla
  uses one angle window for everything in the game and then rolls the cartridge's
  chance; here each surface has its own critical grazing angle, falling as impact
  speed rises — around 17° for concrete, stone and steel, 25° for soil and gravel,
  15° for wood, and 7° for water, which is one of the best-measured numbers in the
  ricochet literature. What leaves is slower and flatter than what arrived. One
  gate sits in front of it all: **a barrier can only throw off what it could have
  refused.** A round that would punch through a roof does that instead of bouncing,
  and a 20 mm table top stops mirroring P90 fire at a standing shooter, which is
  the raid observation the rule came from.
- **A bullet does not disintegrate on tin.** Vanilla rolls the cartridge's
  fragmentation chance against the collider's, and a round that loses is replaced
  by fragments carrying 23% of its speed — 95% of its energy gone. One measured
  raid caught sixty-three of those, the worst being a 5.45 steel core "destroyed"
  by 0.7 mm of sheet metal; one scene prop carried nine times its own preset's
  chance, so two bullets in three came apart on that single object. Break-up is
  now decided by what actually happened to the core. Said plainly, because it cuts
  both ways: with the shipped book that is nearly never, and the real case at the
  other end — a soft rifle bullet coming apart against thick steel — is currently
  expressed as heavy deformation and lost mass rather than as pieces.
- **Glass costs what a pane costs.** A window is fractured out rather than crushed
  through, so it charges a flat energy price: a 9x19 loses about 5 m/s, a birdshot
  pellet loses most of what it had, and one already down to 200 m/s does not get
  through at all. Wire mesh and low grass are the same idea at no cost.
- **What is deliberately left to the game.** Water's penetration (a medium of
  unknown depth), gratings, tall grass, and the default collider an unconfigured
  object gets. Ground and road surfaces — stone, asphalt, soil, gravel — stay
  barriers nothing gets through, because they have no far face to measure a
  thickness against; the shot that skips off a kerb and out the other side is the
  price of that. Every one of these is named in the book as vanilla on purpose, so
  a material left out by accident and one left out by decision can be told apart.
- **Walls do not remember being shot.** A wall that has taken a hundred rounds is
  exactly as strong as a new one, unlike a plate, which wears; concrete spall and
  secondary debris are not modelled at all. And the model inherits whatever the
  level designer drew — map geometry was never authored to be shot through, so a
  door whose collider is twice the door is now a door whose collider is twice the
  door, instead of being averaged away.

*What this is based on:* one law for everything with substance — Poncelet's
two-term resistance, the material's own crushing strength plus the inertial cost
of throwing it aside — with the confinement factor cavity-expansion theory puts
on the static term, checked against Hatcher's white-pine penetration tables.
Steel sheet goes through the same ballistic-limit model the armour section
describes, against structural mild steel's published properties, which is
literally the same material the armour model's one non-armour ladder is measured
on. Concrete's resistance follows Forrestal's cavity-expansion fit, validated
across concrete strengths from 14 to 97 MPa and striking velocities from 250 to
800 m/s, with the NDRC perforation relation for the cone a free rear face throws
off; the check is a published test the fit was not made against, where 120 mm of
ultra-high-performance concrete takes 55 mm from a 7.62 ball and the law says 57.
Critical ricochet angles, velocity retention and the departure angle being
shallower than the arrival come from shooting-incident reconstruction, and the
water figure from Kneubuehl's ricochet work.

## Ammunition and grenade data: normalized against real prototypes

- **Bullet construction comes from a table of real cartridges,** keyed by the
  round's own name: how much of it can deform, and the frontal area and mass of
  its hard core where one is published. A cartridge is the same cartridge in every
  pack it ships in, which was not true before — the character of a round used to
  be inferred from where it sat among whatever other ammunition an install
  happened to have, so clones of one bullet could come out with different physics
  and a plain M80 could be read as an expanding round. Ammunition the table does
  not name still falls back to that inference.
- **Five cartridges carry a measured bullet length now.** No item in the game holds
  one, so the model works length out from how much mass sits behind the calibre —
  right to a fraction of a millimetre for a lead-cored bullet, and short for a
  steel-cored one, because steel is lighter than lead for the same volume. The
  5.45x39 PS came out at 20.4 mm against a measured 24.8; the 9x19 7N31, steel under
  an aluminium jacket, came out at 9.4 mm against a measured 13 — shorter than its
  own calibre, which is a model calling a pistol bullet a ball. That matters twice
  over: length is how wide the wound channel gets once the bullet turns, and it is
  the lever arm a barrier tips a bullet over with. The 5.45x39 PS, the 7.62x39 PS,
  the 9x19 7N31, the 7.62x51 M80 and the 5.56x45 M855 now use the published figure;
  the first three hit harder for it, on the card and in a raid alike, since the
  server bakes the displayed number through the same length the client uses at
  impact. Everything else stays inferred on purpose — a length invented per
  cartridge would be worse than an openly approximate one. `ammo-reference.jsonc`
  moves to version 17 and is rewritten once, with your previous copy kept beside it
  as `.v16.bak`.
- **The 7.62x39 MAI AP is the round its own description says it is.** The game calls
  it a sabot carrying a tungsten carbide penetrator; the mod was reading it as lead,
  because no core was on file for it and lead is what the absence of one means. It
  now carries the hardness of that material, which is what decides everything it does
  against a metal plate. Its mass is also corrected: the card lists the whole
  projectile at a velocity only the penetrator reaches, and the energy that produces
  is half again what a 7.62x39 case can deliver. A sabot round flies as its
  penetrator, so it weighs what the calibre's own energy allows at that speed. Expect
  it to go through steel and titanium far better than before, and through ceramic
  and fabric worse — it was living on borrowed energy.
- **The 5.45x39 PS is the cartridge that is actually issued, and its card says so.**
  The game describes it as GRAU 7N6, and that index covers two different rounds: the
  1974 original, whose core is untreated mild steel, and the 1987 modernisation, whose
  core is a harder steel heat-treated to 60 HRC. The modernisation changed nothing
  visible — not the bullet, not the marking, not the index — which is why one name
  still covers both, and the original has not been produced since. PLATE models the
  round in service: the PS meets armor on its core's own 4.0 mm instead of on the
  whole 5.6 mm bullet, which moves it from well under the PP to just under it. The
  index on the card is corrected to 7N6M to match.
- **Barrels get their muzzle velocity from their length,** by the Le Duc curve
  fitted to published barrel-length ladders, instead of the numbers a pack happened
  to type: an 11-inch .308 shipping at −31% is worth about −16%, and .300 Blackout —
  a round designed to burn its powder in a short barrel — barely cares about length
  at all. Which items this applies to is now read from the item database — the
  item's class, the slots it fits, the properties only barrels carry — rather than
  from its name. Weapon packs register their content as clones named after their
  own locale text, so a name test recognizes no modded barrel at all: in one
  install, 89 pack barrels were being treated as muzzle brakes and clamped to −2%,
  which quietly gave an 8.5-inch .300 Blackout the ballistics of a 16-inch one.
  Lengths and calibers are read in whichever units and trade names the pack wrote
  them in (millimetres, inches, ".300 Blackout", ".338 Lapua"). A weapon with a
  fixed barrel is measured by what it is built as before what it is called: a
  rebrand that ships no model of its own is the weapon it is drawn as, so the
  pack rifle sold as a Century Arms Draco is the vanilla AKS-74U it wears —
  206 mm — rather than the 311 mm of the Romanian rifle it borrowed the name
  from. Failing that, the prototype in the item's name is used, so a rechambered
  AKS-74U is still an AKS-74U even though its internal name says otherwise. The
  reference book carries the weapons the popular
  packs add — AK-15, AK-12K, AK-308, PPK-20, VPO-185, the Draco, the SAK-21, the
  Beretta Storms, the Thompson and others — each with the published figure it
  comes from. A barrel sold under a rifle's name rather than a length takes that
  rifle's, so an "MK-12 Mod 0 Barrel" is the SPR's 18 inches without having to
  say so. A weapon nobody has entered keeps whatever modifier it shipped with
  rather than borrowing from a similar name: an AK-12K is not an AK-12, and it has
  its own 290 mm entry rather than the AK-12's 415.
- **A weapon whose barrel is built into another part is handled as such.** The
  MP5SD's ported 146 mm barrel exists as no item — it is part of the upper receiver
  — and it was being clamped like a muzzle device, which handed the SD supersonic
  ammunition. It now carries a measured figure instead: 285 m/s, the velocity H&K
  quote for it, against roughly 370 m/s for the same ball from a pistol barrel.
  Parts that the database does not identify as a barrel, a device or anything else
  keep whatever modifier they came with and are listed in the mod's report, because
  a barrel mistaken for a brake is invisible in play while an unrecognized handguard
  is one line in a file.
- Every round in the database — including rounds added by other mods — is
  normalized from its physical data. Shotgun shells receive real pellet counts,
  pellet masses and velocities of their prototypes (vanilla systematically
  under-loads pellet count); flechettes behave like steel needles (deep, narrow,
  armor-piercing, low tissue damage); less-lethal and gas rounds stop being
  accidental hand-cannons.
- Grenade fragments get the mass and initial velocity of their real prototypes,
  and the blast strength is scaled from the actual explosive charge. Fragment
  flight range is extended beyond vanilla's short hard cap (configurable).
- Fragments respect fragment-protection ratings: soft armor reliably stops the
  average fragment, while the rare large fragment (base plate, fuze body) can
  defeat low protection classes near the epicenter.

*What this is based on:* bullet cores come from published construction — core
weight, core diameter and core hardness where a maker or a standard publishes
them, and a core is only entered when one of those exists. Where a core's mass
and length are published but not its diameter, the area follows from the alloy's
density; the two tungsten-carbide cores that different makers publish in
different calibres, the M993 and the 7N37, land within four percent of each other
on that arithmetic, which is the only reason to trust the rest of it. Shell and
grenade figures come from open-source prototype specifications — service manuals
and public reference works — for charge weights, pellet counts, fragment mass and
fragment initial velocity.
Pellet masses are not invented but derived from the density of lead and the
nominal pellet diameter, which is what exposes vanilla's systematic
under-loading of small buckshot. Blast strength scales from the actual explosive
charge by the cube-root law that governs blast effect with charge mass, so a
grenade's blast reflects how much explosive it really carries.

## Blood and trauma system

**Vanilla:** a bleed is a damage-over-time tick that chews on limb HP and
eventually times out on its own.

**PLATE:** bleeding is not damage. It is blood leaving your body, tracked as its
own resource, and it kills you on its own terms.

- **Nobody drops on the spot unless the brain, the cord or the heart was hit
  (optional, off by default).** With *Damage lag* on, a hit lands at once — the
  wound, the bleeding, the pain, the flinch — but the health it costs is taken a
  moment later: a random share of up to 5 seconds for a pistol round, shrinking to a
  fraction of a second for a heavy rifle. A shot through the brain, the cord, the
  heart or any other organ lands at once. Separate switches for PMCs, Scavs and you.
- **Bleedings no longer reduce HP at all.** They drain blood volume instead.
  You can be at full health on every limb and still be dying, because the number
  that matters is how much blood is left. Cumulative loss walks through the real
  stages of hypovolemia: racing pulse, tremor and tunnel vision, then no sprint
  and no jumping, then collapse, then death.
- **Pressure is the second number.** What a wound loses depends on the pressure
  behind it, and the pressure is what the circulation can hold with the blood that
  is left. Reflexes squeeze the vessels to keep it up, so for the first fifth or so
  of the volume it barely moves while the heart's output already falls; past a
  third it drops fast, and a pressure that stays below about 30 mmHg for 10 seconds
  is death — around 38% lost for every wound, sooner the faster the bleed. A slow
  bleed you never closed kills differently: the tissues run up an oxygen debt that
  no transfusion pays back within the raid. The HUD shows the pressure under the
  volume, in percent of the resting one, in the warning colour under the shock
  line; the Health tab's blood-pressure gauge is the same figure. For scale, an
  opened aorta kills in about a minute, a femoral artery in about two and a quarter,
  a liver wound in about an hour.
- **Every hole in you bleeds** — as it does in life. Any projectile that opens
  the body opens a bleed; how bad it is follows from the wound channel it cut.
  The wide, ragged wounds bleed the worst.
- **A heavy bleed does not stop by itself while the pressure holds.** There is no
  timer quietly saving you. A light bleed oozes out in two to eight minutes — longer
  the worse the hit that opened it, never more than about 120 ml. A cut vessel or a
  torn organ clots only once the pressure has fallen low, over about three minutes,
  and a transfusion that brings the pressure back up tears the clot off again. Deep
  in shock the blood stops clotting properly: a clot takes twice as long and leaks
  twice as much.
- **Everyone lives under this rule.** Bots bleed exactly the way you do, from
  the same wounds, on the same clock. If two people meet, trade fire, and both
  break contact — both of them quietly bleeding out over the next minute is a
  perfectly normal outcome. Winning the gunfight and losing the raid is a thing
  that happens now, to you and to them.
- **Pack for it.** Dressings, tourniquets and hemostatics are the only thing that
  closes a bleed, painkillers take the edge off what wounds and fractures do to your
  hands, and a blood transfusion kit (sold by Therapist, craftable at the med
  station) and Perfotoran are the only ways to put volume back in during a raid. Going in light
  on medical is now a real decision, not a slot you skipped.
- **A heavy blow to the torso knocks the wind out — armour or not.** Vanilla has
  no such notion: a plate either holds or it does not, and either way you keep
  sprinting. Under PLATE the energy that reaches the torso — behind-armour energy
  on a blocked hit, the stretch cavity's deposit on a penetrating one — drains
  leg and arm stamina in proportion and holds their recovery for up to ten
  seconds. A blocked 12ga slug empties the bar outright; a spent bullet dying in
  the back of your vest does nothing; a volley of buckshot counts as the one blow
  it is. Real thoracic-impact research is where the thresholds come from, and
  every one of them is a config knob, switchable per side with your own half in
  the survivability section. What a winded bot does about it — ducks into cover,
  or after a full-severity blow falls back dazed and fires blind around where the
  shooter stood — is part of the bots' behaviour (below).
- A destroyed abdomen bleeds into the belly, behind-armor trauma to the torso or
  head bleeds into a cavity, and nearby explosions can add blast barotrauma —
  no dressing or tourniquet reaches any of those three. A hemostatic stimulant does:
  Zagustin, AHF1-M and Perfotoran stop internal bleeding as they stop the external
  kind, and while one acts no new bleed opens, inside or out. A destroyed limb bleeds
  hard but out in the open, so a tourniquet or a hemostatic still answers it.
- **Perfotoran puts blood back.** It is modelled on Perftoran, a blood substitute as
  well as a hemostatic, so one dose also restores 400 ml of volume, as a blood pack
  does.
- **Where the rest of a hit goes is a setting** (`Damage overflow`, section 3,
  applies to bots too; vanilla by default). Vanilla spreads whatever a hit leaves
  past a destroyed arm, leg or stomach over every surviving part, head included.
  That is how shot-off legs kill — and how a stomach that is already destroyed passes
  every later hit on to the whole body, so a bot shot nine times in the belly can die
  of a head nobody touched. Six choices: the game's spread as it is; the same spread
  with your own share per source (three sliders — arms, legs, stomach — starting at
  the game's own 49, 70 and 105%); only into the part the source is attached to (an
  arm or the stomach into the thorax, a leg into the stomach — and once the stomach
  is gone, a leg's damage stops there); the same, but with a leg's damage carried on
  through a gone stomach to the thorax at both shares; only from the stomach into the
  thorax; or none.
  In every mode the part itself takes its damage, blacks out, bleeds and cripples.
  The abdomen already kills in the model's own ways — an organ hit, a wound that
  reaches the chest, the internal bleed of a destroyed stomach — so the spread is a
  second route on top of them, and turning it off is not a free pass.
- Blood carries over between raids and regenerates slowly out of raid — walking
  out of one fight half-empty is a problem you take with you into the next one.

*What this is based on:* the blood pressure model follows **ATLS** — Advanced
Trauma Life Support, the American College of Surgeons' trauma protocol taught to
emergency clinicians. Its four classes of hemorrhagic shock are the skeleton of
the whole system: the thresholds where the tiers switch are the ATLS blood-loss
classes, and the symptoms attached to each tier are the ones the protocol lists
for that class — racing pulse and anxiety first, then falling pressure with
confusion and collapsing motor control, then the pre-coma state, then circulatory
arrest. Total circulating volume is 70 ml per kilogram of an 85.5 kg body (the
mean of the US Army's 2012 anthropometric survey), just under six liters. The
pressure follows Guyton's circulation: only the stressed share of the volume
(about 30% at rest) drives the heart's output, the reflexes recruit the rest within
about 30 seconds, and the wound flows in proportion to the pressure. Vessel rates
are anchored on measurements — a 6 mm femoral puncture in swine bleeding 15.4 ml/kg
in 45 seconds sets how much more an opened artery carries than at rest — and the
clotting thresholds on the swine aortotomy series where bleeding held at about
40 mmHg survived and resuscitation to 80 mmHg killed. The lethal oxygen debt is the
LD50 measured in three species. This is what makes a tourniquet applied late still
worth applying.

## Bots: they value their life

**Vanilla:** a bot treats itself only with a medkit — the tourniquet and bandages
in its pockets are loot — and drops the treatment the moment anything hits it. It
has no idea it is bleeding out, never fires at a shooter it cannot see, and a scav
never leaves the map. SAIN sees a bot's health only as hit points.

**PLATE:** each PMC, scav, marksman, raider and rogue gets one more layer in its
head that reads what the blood system knows about it — how fast it is bleeding,
how long it has, whether anything in its pockets can stop it, whether its legs
still carry it — and acts on it. Bosses, their guards and cultists keep their own
scripts. Works with the game's AI and under SAIN alike. Every scenario has its own
switch in section 9, and the whole module one in section 1.

- **It understands, then acts.** A wound is noticed a few seconds after it happens,
  and at once when the blood loss takes it a stage down.
- **It stops the bleeding with what it carries.** A tourniquet for an artery, a
  bandage for a light bleed, a splint for a broken leg, a medkit for health — the
  right item for the wound, not only medkits. With time to spare it runs to cover
  away from the threat and treats the wound there; with a minute or less, or no legs
  to run on, it lies down where it is and treats it lying. A graze no longer makes it
  drop the tourniquet halfway.
- **A hemostatic goes in first when time is short** — two seconds, wherever it
  stands — and always for a bleed inside, which nothing else reaches.
- **With nothing to stop it, it leaves.** A bot bleeding out with no cure heads for
  the nearest exit it can reach in time and leaves the raid there. Shot at on the
  way, it stops to shoot back for a few seconds and runs on.
- **With nowhere to go, it makes a stand.** No cure, no exit in reach, a minute
  left or legs gone: it goes down, calls for help and fights from the ground. Very
  rarely, with a grenade and you close by, it pulls the pin and keeps the grenade.
- **Winded, it ducks.** A heavy blow to the torso puts it in a crouch and out of
  the line of fire; a crushing one, with no cover near, onto the ground; a
  full-severity one dazes it — it falls back and fires blind around where the
  shooter stood.
- **On a broken leg it holds,** from cover, shooting what it sees, and splints the
  leg when it can — instead of rushing you on one foot.
- **Shot at from nowhere, it takes cover and fires back** at where the shots came
  from. Shot at with no idea from where at all — a sniper — it goes flat at once and
  crawls to cover without standing up.
- **Comrades look after each other.** A bot bleeding with nothing to stop it waits on
  the ground while a comrade carrying a tourniquet, a bandage or a hemostatic comes
  over and treats him with it — the comrade's own item, spent from his pocket, taking
  the time it takes. A wounded bot in cover asks its group for cover fire.
- **Bots are afraid.** Hits, bullets past them, comrades killed and their own blood
  loss raise a running fear that quiet lets fade — faster to rise in a scav than in a
  PMC, and under SAIN by personality. Afraid, a bot holds from cover instead of going
  after you; very afraid, it falls back well away from you and stays back until it
  calms down; past its limit, it goes flat for a few seconds. Outnumbered, it starts
  afraid. A comrade killed beside it is a spot it gets away from.
- **A plate that held can still knock a bot down** — tactically: a heavy blow on the
  armour makes it duck into cover as a winded bot does.
- **A grenade held ready falls live.** Whoever dies with a grenade in the throw —
  pin out, lever held — drops it with the fuse running. The game made it vanish.
  You too. Toggleable (section 2).

*What this is based on:* the time a bleeding body has is the blood system's own
arithmetic — the volume above the death threshold over the rate it is actually
losing — read pessimistically, so a bot fears early rather than late. The
thresholds are where a decision changes: the seconds a tourniquet takes against
the two of an injection, the minute a man with an arterial bleed has to do one
thing. The medicine is chosen by what each item treats in the game's own data,
never by its name, so items added by other mods are understood too.

## Quality of life

- **Blood volume is readable on screen.** Vanilla has no indication of blood loss
  at all, because vanilla has no blood: the panel is a drop, the volume, and the
  ATLS tier you are currently in, with the loss rate underneath it while
  something is actually draining. It is built out of the game's own interface
  font and sits where you put it. You choose whether the volume reads in
  millilitres or as a percentage, and what the zero of the scale means — the
  whole body, where a full 5000 ml is full and death arrives around 2500, or
  only the blood that can actually be lost, where zero *is* the death point and
  a healthy body reads 2500 ml or 100%. The first is the more honest number, the
  second the more honest gauge of how much trouble you are in.
  - The panel can also count down the seconds to the next hypovolemia tier and
    to bleeding out. That one is **off by default**, on purpose: it is an
    affordance no person has. Blood loss is not a quantity a casualty perceives,
    and a clinician grades shock from pulse, blood pressure and mental state
    rather than predicting a clock — badly, at that. Showing a volume at all is
    the ordinary licence of a status indicator; a countdown is a prediction the
    character could not make, so the mod does not hand it out unasked.
- F12 menu holds the gameplay-level settings, including a **damage scale** and a
  **bleed rate** multiplier (from bullet-sponge to instant-kill for the curious),
  set separately for you, PMC bots and Savage-side NPCs — so "I want a fair fight
  but scavs should not bleed out in the woods" is two sliders. Fine-tuning —
  material profiles, model constants — lives in the config files next to the
  mod, server side and client side.
- **Each half of the mod is a switch.** Ballistics, the blood system, obstacle
  physics and the debug overlay turn on and off independently in F12, and off means
  vanilla for that half rather than a softened version of it.
- **The mod writes no logs unless you ask.** Turn on `Log events to file` (F12,
  section 6) and an event journal records every hit with its full physical
  breakdown — who fired, from what weapon, into whom, and what the round did on the
  way. It is written to two files, not one: `events.log` takes everything unfiltered, because that is what
  a bug report is built out of and it is the version you cannot reconstruct
  afterwards, and `events-player.log` takes only what your own shots produced,
  because finding your three doorways in four thousand lines of other people's
  firefights is not reading. The names in them are the templates' internal ones,
  because the display fields BSG leaves on cloned items lie wholesale: by those,
  every .50 AE round "is" a 9x19 PSO and the Desert Eagle "is" an M1911. Switch it
  on, reproduce the problem and attach the journal to the bug report. `Verbose
  logging` adds the informational lines to the BepInEx log; without it the mod logs
  only failures.
- **Obstacle traffic has a file of its own** (`events-obstacles-hits.log`, off by
  default), because a firefight in the open generates a wall hit for every round
  that misses and it used to be the bulk of the journal. Two modes: one line per
  wall per bullet, with the model's decision and the game's outcome side by side, or
  the hits collapsed into one line per object per fifteen seconds for walking a map
  and seeing what is made of what.
- **Optional 3D markers show where your bullets actually went** (off by default): a
  cross at each impact with a ray back along the line of arrival and a label —
  actual wound HP (`F`), blunt HP (`B`) and armor durability lost (`A`) on a body,
  the material and the thickness charged on an obstacle, with the verdict in the
  colour: through, stopped, or bounced. Markers on a body hang off the bone, so
  they follow the target and stay put where he falls, which is the whole point of
  walking up afterwards to see where you hit him.
- **A body you search can show you how it died** (`Corpse health tab`, off by
  default). Next to LOOT sits a HEALTH tab with the bot's own health screen as it
  was at death: silhouette, HP, effects, and the hit icons the game otherwise only
  draws for you after a raid. Hovering an icon lists the shots that hit that part, in
  your game's language, one row per shot: the bullet, its continuation through the part
  and its fragments are one row with the health they cost together, under the name of
  what did it — the cartridge, the weapon of a blow (a sledgehammer, a bayonet), a fall. The short view
  gives that health, coloured by what cost it — red when a critical organ was struck
  (the organ is named at the end of the row), orange for a wound channel, yellow for a
  blow with no channel (behind armour that held, a blast, a fall), green for nothing —
  with a plus when part of it spilled into other parts; whether the armour held (■) or
  was pierced (□) and the durability it lost, and only a wound channel counts as
  pierced; the debuffs the shot left, drawn with effect icons and named in a legend on
  the health screen (the LEGEND checkbox under DETAILS, `Ledger legend`) — heavy, light and internal bleeding, a
  fracture, being winded, a contusion, tremor, pain, the part destroyed; and the game's lethal-wound icon leading
  the killing shot's row; the health and armour columns are headed in both views. What
  spilled into a part from a hit elsewhere (the game's damage overflow, a stomach wound
  blacking out the chest) is a row of that part marked ←. Two or more alike rows that
  did nothing — the rest of a burst into an arm already shot away, a plate stopping round
  after round — fold into one row with how many and what they added up to. The detailed
  view adds what was dealt as wound and as behind-armour trauma, which pieces of armour
  the shot met — F/B/L/R for the plates, the same in lower case for the built-in packs,
  a short word for a collar, a groin guard or a helmet's parts — and the round's energy
  on arrival, before the armour took its share. A bullet carrying on inside a part it already
  wounded, or a plate pierced with nothing behind it, leaves no empty row. A body keeps
  every hit that changed it, however long the fight: only rounds that changed nothing (into
  a limb already shot away, into a plate that held) are thinned past a cap. Hold
  Shift over an icon for the other view; `Ledger details` (or the DETAILS checkbox in the
  screen's top-left corner) picks which one opens. Being winded — the game's stamina-to-nothing effect, which the
  mod puts on after a hard blow behind armour or heavy blood loss — shows in the health
  panel with an icon and a name; it used to be a blank icon labelled
  "StaminaZeroEffect". The blood he had left sits in the
  screen's own blood-pressure gauge, the one your Health tab uses; hovering it lists
  every body part that bled — how fast it is losing blood, how long it has bled, how much
  went out of the body and how much into it. Hovering the overall health shows the hit
  totals and what killed him — the part, the round, what it cost and the organ, or the
  volume he bled out at. Nothing is drawn over the screen itself. A gut wound that kills
  by reaching the chest is that shot's row on the chest.
  Bodies the map places from the start were never anyone and get no tab. Medicine
  dropped on a corpse's limbs stays in your bag.
  - The same ledger extends your own Health tab in raid: hit icons with the numbers
    and the blood tooltip, live. Blood lost is a history, not a wound list — a
    tourniquet stops a part bleeding and never takes back what it lost. After the raid
    your health on the result screens carries the same: the hits of the raid with their
    tooltips, the blood and the totals, and the mod's statuses you ended it with.
  - After the raid, the kill list opens your kills the same way: the list moves aside
    and a panel beside it shows the selected victim's health as it was at death — the
    game's own after-raid health preview, with the same hit icons and tooltips, the
    blood and the totals — so a body you never got to search can still be read. The
    first victim opens with the screen; rows light up under the pointer and stay lit
    when chosen, as the game's lists do. Kept until your next raid starts.
  - It is a record, nothing more: no hit, bleed or effect changes because it is on.
    A hit that cost no health at all (a stop with no blunt injury) is in the totals but
    gets no icon, because the game only draws icons on parts that have lost something.
- **Two field aids sit in the debug section for anyone auditing the model**
  (both off, both neutral at their defaults): a ghost mode where bots neither see
  nor hear you and groups already hunting you forget you within a couple of seconds,
  and a movement-speed multiplier for you alone. They exist for surveying a map's
  cover without a firefight, not for taking into a real raid.

## Compatibility note

PLATE derives behavior from physical data: masses, velocities, calibers,
materials. "Fun" mods that ship deliberately unrealistic ammunition or armor
stats (thousand-damage bullets, weightless pellets, paper plates with high
class numbers) will produce unpredictable — sometimes hilarious, sometimes
broken — results in combination with PLATE. Mods that overhaul the same systems
(ballistics/armor/medical overhauls) are incompatible by definition. Co-op
(Fika) is untested.

The obstacle module reads the maps as they were built: the material the level
designer stamped on a collider, the word he wrote into its name, and the shape he
drew. A custom map or a map edit is handled by the same rules and falls back to
the material's own figures wherever it names things differently — it will not
break, but an object nobody has looked at is priced as the average of its kind
rather than as itself.

The server's `/plate/ammo-data` route also publishes two figures per cartridge for
other mods to read: the mass that actually leaves the muzzle (a sabot round with its
sabot) and the published powder charge, which `ammo-reference.jsonc` carries for seven
cartridges as `ChargeG`. PLATE itself does not use either.

## Release history

### 1.6.0

Bots that act on their own wounds, a circulation that bleeds by pressure, organs
placed by anatomy, and a health screen for every body you search or kill.

#### Bots

- **Bots value their life** (new module, `Bot behaviour`, section 1; scenarios in the
  new section 9). PMCs, scavs, marksmen, raiders and rogues act on their own wounds:
  inject a hemostatic, hide and treat, lie down and treat, run for an exit, make a
  last stand; they duck when winded, hold on a broken leg and fire back at a shooter
  they cannot see. They treat with the item that fits the wound — tourniquet,
  bandage, splint, medkit, hemostatic — and a graze no longer cancels a treatment.
  A comrade treats a bleeding comrade with his own item; bots carry a running fear
  (hits, near misses, fallen comrades, odds) that makes them cautious, fall back or
  panic; they go flat and crawl under a sniper and get away from a comrade just killed.
  Works under SAIN. See "Bots: they value their life".
- **The winded disorientation became the bots' Dazed scenario** and is now on by
  default with the module. Its numbers carry over from the old keys.
- **A grenade held ready falls live when its holder dies** (`Armed grenade drops on
  death`, section 2, on). The game made it vanish.

#### Blood

- **Blood flows by pressure.** The circulation is modelled after Guyton: only the
  stressed share of the volume drives the heart's output, the reflexes squeeze the
  vessels to hold the pressure, and a wound bleeds in proportion to it. Death comes
  when the pressure stays below about 30 mmHg for 10 seconds — around 38% of the
  volume lost — or, for a slow bleed left open, when the oxygen debt reaches its
  lethal level; *Death threshold* (half the volume) stays as the backstop. The HUD
  shows the pressure under the volume. See "Blood and trauma system" for the
  numbers.
- **Bleeds stop the way bleeds stop.** A light bleed oozes out in two to eight
  minutes, by the damage of the hit that opened it, and the game's effect is taken
  off. A heavy bleed, an opened vessel or a torn organ clots only once the pressure
  has fallen low, a transfusion that raises it tears the clot off, and deep shock
  slows clotting.
- **Vessel rates are measured, not guessed.** An opened artery bleeds its resting
  flow times *Open vessel flow gain* (3.5): the femoral about 23 ml/s, a destroyed
  abdomen 40, the liver 3, an opened aorta or heart the whole cardiac output. Rates
  you had changed keep your values.
- **The blood volume follows the body.** *Blood volume max, ml* is retired: the
  volume is *Body mass, kg* (85.5) times *Blood per kg, ml* (70), just under six
  litres, and the same body mass scales blunt trauma and the oxygen debt. A
  changed *Cardiac output cap* carries across to *Cardiac output at rest*, a changed
  BABT body mass to *Body mass*.
- **The HUD writes the volume in litres** to the hundredth, as the Health tab does
  ("4.50/5.99 L"). The *Units* setting is moved to litres once; millilitres remain a
  choice.
- **Hemostatic stimulants stop internal bleeding.** Zagustin, AHF1-M and Perfotoran
  close the internal bleeds as they close the external ones, and while they act no
  new one opens. **Perfotoran also restores 400 ml of blood volume.**
- **Internal bleeding shows on its body part.** It used to cost blood with nothing in
  the health panel to say so; the part now carries an internal-bleeding effect with
  its own icon, one per part, for as long as the bleeding lasts — the rest of the raid.
- **Being winded shows in the health panel** with an icon and a name; it used to be a
  blank icon labelled "StaminaZeroEffect".

#### Anatomy and wounds

- **Hitbox anatomy.** What each of the game's hitboxes stands for is now written
  down (docs/MODEL.md, "Hitbox anatomy") and the model follows it. Armour-plate
  colliders are armour only: a hit on a plate is measured from where the round
  enters flesh behind it, the gap between plate and body is not tissue, and the
  wound lands in the part whose flesh was actually crossed (the back plate hangs
  over the pelvis). The thin boxes on the back and the abdomen are the skin of
  their volume, not bodies of their own: a round that crosses from one box of a
  part into the next is one wound, not two — including the box of a back plate
  whose flesh along the shot is the part just crossed. Before this, a round under
  the lower edge of a chest plate was charged a 450 mm *chest* chord with no
  chest tissue on the line, and a round through the pelvis was wounded twice. A
  panel such a round meets from inside, on its way out, still wears, and bruises
  nothing: it is pushed away from the body, not into it (a rifle round leaving
  the pelvis into the back panel used to be read as a lethal blow to the
  abdomen).
- **One wound per crossing of a body part, exits included.** A bullet that left one
  hitbox of a part through its back face and went into another hitbox of the same part
  (out of an abdomen half and into the pelvis behind it) was wounded into that part
  again, though its first wound already ran to the part's far side.
- **Organs are the body's, not the collider's.** The channel is tested against
  every zone of the body from the flesh entry: a round through the orbit against
  the brain, through the front of the neck against the cord at the back, through
  a plate against the liver behind it. The liver sits in the right abdomen
  (upper two thirds of `RightSideChestDown`); the spinal cord is a central strip
  of 15% of the back skins' width, crossed only when the channel runs at least a
  third of its thickness inside it (*Organ: spine strip crossing share*), so a round
  that clips its corner does not sever the cord; the lumbar spine (`PelvisBack`)
  never kills; the brain is the inner 90% of the skull colliders with 20 mm into it
  lethal; the cervical cord the inner 70% of the neck colliders. A lethal zone kills
  through its own part: the entry wound stays what it is and the death goes to the
  zone's part — to the chest for a zone of the abdomen, which cannot kill by itself.
  The flat head and neck damage multipliers are gone — the face, the jaw and the
  ears are ordinary tissue; the front of the neck bleeds. A changed *Vital
  multiplier: brain* carries over to the brain zone's severity; the jaw and neck
  multipliers are retired.
- **Organs placed by anatomy.** The heart is no longer the whole middle third of
  the chest front to back but a block of about a litre behind the sternum, left of
  the midline. New zones: the spleen, the aorta (chest, abdomen and pelvis) and the
  femoral and iliac arteries. The aorta and the spleen bleed internally — the aorta
  at the full cardiac output, the spleen at a share — and kill by blood loss, not on
  the spot; a spleen torn at its hilum bleeds at the full rate. A channel across the
  femoral or an iliac artery always opens a heavy bleed at the arterial rate,
  replacing the old 40% roll; a part already bleeding heavily is re-rated to it, and
  a light bleed never replaces it. The *Femoral artery chance* setting is retired.
  Each zone's geometry is a line in the config.
- **A bullet's way out opens no organ.** Organ zones are tested only on hits the game
  applies. The collisions of a bullet leaving a hitbox, which the game discards, used
  to open real internal bleeds — the same liver several times over on one bullet's
  way out.
- **The stretch fades away from the bullet.** A temporary cavity that reached an organ
  used to bring its severity by how far the cavity reached into it alone; now also by
  how far the organ lies from the wound channel — in full beside the channel, none at
  the cavity's edge (1 − (d/r)²). An organ grazed by the edge of a pistol's cavity
  barely adds to the wound.
- **Lumbar paralysis.** A channel through the lumbar spine used to break both legs
  with the game's own fracture, which a splint then fixed. It now paralyses them: a
  health effect of the mod's own, with its icon in the health panel, lasting the
  raid — down at once wherever the body stands, held still until it is down, no
  getting up (not even for a bot's grenade), crawling at a limited speed, no sprint,
  no jump. It adds no damage multiplier; what it costs is the legs. Fractures come
  only from hits on the limbs. Settings: *Lumbar paralysis* per side (bots on, you
  off by default), *Paralysis crawl speed*.
- **No damage below one point.** A projectile hit's wound and its behind-armour blow
  are each dropped to nothing when below 1 HP (*Minimum hit damage*): the hit still
  registers, but a plate stop that used to shave a tenth of a point now costs none —
  and brings none of what a blow brings either: no winded, no chest pain, no
  contusion, no internal bleed. A wound dropped to nothing opens no bleeding. A wound
  an organ zone made fatal is never cut.
- **Damage lag.** Optional stopping-power latency, off by default for everyone: a
  hit's health is taken a random moment after the hit, up to a cap that falls with
  the projectile's energy (about 5 s for a 9x19, 0.2 s for .50 BMG); hits that reached
  the brain, the cord, the heart or any organ zone land at once, and so do falls,
  bleeding ticks and self-inflicted harm. A second hit on a part still owed the first
  spills exactly what the game would have. When the target dies of something else
  first, every hit still on its way to a part that still stands lands at that moment;
  what was on its way to a part already destroyed is dropped.

#### Armour

- **The soft panel behind a pierced plate is the second layer.** A plate
  carrier's panel (Slick, Tactec, AVS, CPC and the like) always was: the game
  iterates it in the plate's own collision and the model decided it with the
  post-plate state. The panels of 6B13, 6B43, Zhuk, Redut, IOTV and most other
  vests are named on the flesh instead, and the game meets them one collision
  later — after the model had already measured the wound and sent the round on
  with a body-exit speed, so they either blocked a spent round or were never
  asked. They are now decided behind the plate, before the wound, once; the round
  the plate hands on leaves with the armour's exit speed, continues into the part
  whose flesh it was measured on (the back plate hangs over the abdomen), and
  rolls no second bone there. Before this, a 6B43 with its plate pierced
  protected worse than a 6B43 without plates at the same spot.

#### Damage overflow

- **`Limb hits can kill` became `Damage overflow`** (section 3, applies to bots too;
  vanilla by default). The old switch could only stop arms and legs from spilling
  their excess over the body; a destroyed stomach kept passing every later hit on to
  the head and the limbs. Now there are six modes — the game's spread, the same with
  your own share per source (arms, legs and stomach sliders, starting at the game's
  49, 70 and 105%), only into the attached part (with or without a leg's damage
  carrying on through a destroyed stomach to the thorax), only stomach into thorax,
  or none — and the change takes effect at once. If you had turned `Limb hits can kill` off,
  your setting arrives as the custom spread with arms and legs at 0%, which is exactly
  what the old switch did: the stomach still spills as in vanilla until you pick
  another mode.

#### Health screens

- **New: a HEALTH tab on searched bodies.** Turn on `Corpse health tab` in F12
  (section 5, takes effect at once) and a body's search screen gets a second tab next
  to LOOT: the bot's health screen at the moment of death, with hit icons whose
  tooltips list the shots in your game's language, one row each — a short view (health
  lost, coloured by what cost it — red for an organ the channel went through, orange
  for a wound channel or an organ only the stretch reached — whether the armour held,
  the debuffs the shot left, the organ, the spill into other parts) and a detailed one
  that adds what was dealt as wound and as behind-armour trauma, which armour pieces
  were met and the round's energy on arrival. A shotgun shell's pellets are one row,
  and a burst that did nothing more than renew pain folds into one. Health the body got
  back — a medkit, a stimulant, surgery — is a green row of its own, and a part healed
  back to full keeps its hits on screen. Shift over an icon shows the other view;
  `Ledger details` in F12, or the DETAILS checkbox on the screen, picks the one that
  opens, and the LEGEND checkbox (`Ledger legend`) names the debuff icons. His blood is
  in the screen's blood-pressure gauge, as yours is on your Health tab, and hovering it
  lists the parts that bled — rate, how long, how much out and in; hovering the overall
  health shows the hit totals and the cause of death. Advanced key
  `Corpse ledger: max hits per victim` (64) bounds the record in a long raid; a hit
  that changed the body is always kept.
- **Your own Health tab in raid gets the same ledger.** Hit icons with both views and
  the blood tooltip, live; the hit icons are the ledger's own, so they stand for the
  same hits the tooltips list, once each.
- **Your health after the raid shows the raid.** The after-raid screens that show your
  health carry what a searched body's screen does: the raid's hits with both tooltip
  views, the blood tooltip and the totals. The mod's own statuses — paralysis,
  internal bleeding, being winded — show there with their icons; they are not saved to
  your profile, and the treatment screen does not offer to heal them.
- **Your kills' health on the after-raid kill list.** With `Corpse health tab` on, the
  kill list makes room for a panel beside it, in the list's own style, showing the
  selected victim's health as it was at the moment of death: HP and destroyed parts, the
  effects it died with, the hit icons and both tooltip views, the blood and the totals —
  the corpse tab's screen, for bodies you never searched. The first victim opens with the
  screen; a row is highlighted under the pointer and stays highlighted when chosen, the
  way the game's own lists behave. The record is kept from the raid's end until the next
  raid starts.

#### Logging

- **The mod writes no logs by default.** `Log events to file` (section 6) is off: the
  event journal is something you switch on to reproduce a problem for a bug report.
  A journal left at its old default is switched off once; one you had set yourself to
  on cannot be told apart from the default and is switched off too. The startup,
  data-loading and HUD lines in `BepInEx/LogOutput.log` now need `Verbose logging`,
  and the server's startup summary is a Debug line. Failures are logged as before.

### 1.5.1

A maintenance release. Ballistics, armor and trauma behave as in 1.5.0, with one
fix for installs that rescale item weights.

- **A lighter backpack no longer makes thinner plates.** Plates the book has no
  product or class figures for take their thickness from their own mass, and that
  mass was read straight off the item card. Mods that ease carrying rescale every
  card, so a weight multiplier of 0.5 gave every such plate half its steel or
  ceramic. The server now measures the rescale against the vanilla Makarov pistol
  and takes the plate back to its real mass before deriving thickness. Installs
  without a weight mod see no change.
- **The ammunition reference book moves to version 23.** It adds the published
  powder charge (`ChargeG`) for 7N6, M855, M193, 57-N-231, M80, 57-N-323S and
  57-N-181S, and `/plate/ammo-data` now also sends each cartridge's launch mass and
  charge for other mods to read. PLATE itself does not use them. Your
  `ammo-reference.jsonc` is rewritten once on the first server start, and the
  previous copy is kept beside it as `.v22.bak`.

### 1.5.0

Behind-armor trauma now defaults to an Extended path that follows the resolved
armor hit instead of assigning a fixed injury tier from the incoming round.
Simple remains available as a compatibility choice for the established
stopped-round response.

- **Extended BABT accounts for the hit that actually happened.** It consumes the
  incoming and outgoing projectile state from every armor component, including
  retained and ejected mass, local wear, construction and impact angle. One
  aggregate energy-and-impulse ledger drives one armor/body response, so a stack
  cannot spend the same impact once per layer. Both stops and penetrations can
  transfer blunt injury to the chest or abdomen.
- **The new response is physically bounded and honest about its limits.** Plate,
  laminate, soft-armor and ceramic/backing reductions carry explicit evidence
  status. What the mechanics cannot compute delivers no blunt injury at all,
  with the reason in the journal and a count in the raid summary; there is no
  estimate in between. The estimate that used to stand in — projectile energy
  loss times the game's blunt throughput — priced the same plate hits a hundred
  times above the mechanics and could kill through a pierced plate on its own.
  Built-in hard inserts (6B5, Kora-Kulon, UNTAR fronts) and two-layer stacks
  (a plate over a soft panel) now compute mechanically: fractions of a hit
  point where tens used to appear.
- **Blunt trauma has a spot, a direction and a pad.** Where the round struck the
  plate decides how much of the plate's bulge it excites — a centre hit all of it,
  an edge hit none — and what lies behind the spot along the plate's normal
  decides whether there is a body to bruise at all: the lower edge of a back plate
  hanging below the pelvis bruises nothing, a back plate over the pelvis bruises
  the abdomen, a tangential hit delivers only its normal push. The soft panel
  behind a plate is the trauma pad: it crushes under the bulge and the body sees
  no more than its crush plateau until it is crushed solid, so a vest with a plate
  over its panel protects better than a bare carrier. And the injury is read from
  how the chest wall moved — the Viscous Criterion and the compression fraction
  for the chest, the peak footprint pressure for the abdomen — translated to AIS
  and then to hit points on the organ zones' squares, instead of taxing the energy
  that happened to be dissipated near the body. In Simple mode a round that
  pierced a plate and stopped in the panel is one blunt response, the mean of the
  two layers, never two.
- **A vest panel protects the side of you it is sewn into.** The game applies
  whichever panel is named on the hitbox a round touched first, and tells your
  back and flanks from your front only by thin skins laid over the torso box:
  a round that comes in over the shoulder from behind, or into the flank above the
  side skin, or up through the bottom, meets the box itself and is stopped by the
  *front* panel. Now the face of the torso the round entered through decides which
  panel answers — front, back, left or right — and a panel that is not on that
  face is simply not there: it decides nothing, loses no durability. Which panel
  a face answers to is read off the character's own hitboxes at the hit — the
  skin lying on that face, nothing where the two halves of the abdomen meet,
  the box itself where its face is the body's surface — rather than from a list
  that could drift from the rig. A flank panel reaches up to the armpit, since
  nothing in the game's own data covers the chest's flanks and a vest's side
  section does.
- **Modded plates get blunt trauma too.** Plates from item packs are named by the
  pack's own convention, and the name test the mod used to recognise a plate
  recognised none of them; they lost their flexural span and with it the whole
  mechanical blunt-trauma path (a Hesco 3800C from Epic's AIO stopped a round and
  bruised nothing). A plate is now recognised from the item database — its class
  and the zones it protects — the way barrels already are.
- **The body behind the armour is the pendulum's body.** The chest and the
  abdomen used to be a mass behind a numerical spring a hundred times stiffer
  than anything in a human — a solver convenience — and the force that spring
  produced was read as the injury. Every output depended on it: stiffen it ten
  times and the force on a stopped .408 rose five times, the work on the body
  three, with no limit in sight; and the abdomen, a sixty-gram slab behind it,
  read every stopped round as a maximal injury, a 9x18 included. The body is now
  the lumped chain the impact-biomechanics corridors were fitted with — skin,
  chest wall, a visco-elastic ribcage stage and a free torso for the chest
  (Lobdell), and the same chain reduced from the published abdominal corridors
  for the abdomen — with every number carrying its source, and a test that
  drives each chain with the laboratory pendulum its corridors came from and
  refuses a result that moves when the solver is told to step twice as finely.
  The force on the body is the force a load cell would read; the abdomen is
  judged by the three criteria its literature uses — viscous criterion,
  compression and force — at their published tolerances, not by a pressure that
  was never measured.
- **A plate bends as a plate, a soft panel bulges as a cone.** The mechanics
  used to hang the few grams of plate under the bullet on a spring as stiff as
  the whole plate, a 100 kHz vibration no plate has, which both cost more
  integration than the hit was allowed (nine stopped rounds in one raid bruised
  nothing because the solver gave up) and made the bruise depend on how wide the
  bulge footprint was assumed to be. A rigid plate now translates and bends in
  its own first mode, with the footprint only bounding how much of the round's
  energy that mode may take; a woven panel's bulge is a cone that carries the
  round's momentum and grows as it deepens, taking up fabric as it goes — which
  is how a soft vest absorbs a round, and why its back face moves fast and
  shallow where a plate's moves slow and wide. The fabric joins the cone the way
  mass joins anything inelastically: momentum kept, the energy of the merge
  written down, and nothing handed back on the rebound (a first version let the
  cone shed its fabric as it sprang back and lost a third of the round's energy
  from the books, so every round through a soft panel bruised nothing); a round
  the panel stopped rides the cone rather than standing in for fabric, so the
  cone grows from the first millimetre whatever the round weighs.
- **A soft vest's bruise is read in the standard's clay.** The body chain above
  is the pendulum's: its skin is as stiff as a 15 cm face and its criteria
  measure a chest wall, so a woven panel's cone — a few grams and the round it
  stopped, still fast after a few millimetres — dented it like a hammer and the
  chest-wall criterion read every pistol round stopped by a thin vest as a
  lethal blow (nine such stops in one raid, each at the cap). A cone is now
  pressed into the witness soft armour has been judged in since the 1970s: the
  rigid-plastic clay of the backface-signature standard, with its yield pressure
  derived from the standard's own calibration drop, giving nothing back. The
  crater is the backface signature, and it is read the way the field reads it:
  the depth at which recreated field cases bruised and no more is AIS 1, the
  depth at which they did worse — the standard's 44 mm limit — is AIS 4. The
  cone starts at the round, not at a plate's bulge, and the clay charges its
  pressure per volume displaced, so the standard's own 9 mm shot leaves 34 mm
  where the standard expects it; a 9x19 stopped by a class-2 vest leaves 29 mm
  and some five HP of bruise, a .45 AP 35 mm and about twenty-five.
- **The old injury scale remains available unchanged.** The new regular F12
  `BABT model` choice defaults to `Extended`. Selecting `Simple` restores its
  2 HP plateau and 40 HP maximum. `Extended` has no fixed HP limits for hits it
  can resolve or safely estimate. The existing BABT enable switch still controls
  both modes.
- **Body markers now show the complete hit account.** `F` is wound HP, `B` is
  blunt HP and `A` is the armor durability lost across the matching hit's layers.
  Wound and blunt values are allocated from the actual health loss, including
  overflow and health multipliers, instead of displaying requested damage as if
  it had necessarily been applied.
- **The armor reference book now carries versioned BABT inputs.** Version 22 adds
  material stiffness and damping, construction form and geometry, provisional
  thorax/abdomen body profiles and numerical acceptance limits without changing
  the established penetration thicknesses or protection classes. Existing user
  books are backed up and refreshed by the normal versioned migration.

The Extended path is an engineering reduction, not a claim of experimentally
validated back-face deformation for every armor product. Its equations, sources,
refusals, numerical checks and remaining live applicability gaps are recorded in
[`docs/BABT.md`](docs/BABT.md).

### 1.4.1

Armor cards now say what their paperwork says, and class 0 finally works as an
actual anti-fragment rung instead of a UI trap. This release also corrects the
soft-armor ladder that was one step too low during the Br conversion.

- **The number on the card is the Br number.** Class 1 is Br1, class 2 is Br2,
  and so on; class 0 is the sub-Br1 anti-fragment tier. Certificates and passports
  override Tarkov's labels in both directions. That fixes entries such as the
  Level IIIA Crye AirFrame and keeps both Zhuk carrier skins at the same Br1 soft
  package even though their fitted plates differ. Class 6 remains intentionally
  empty: that rung belongs to the 12.7 mm AP threat in the amended standard.
- **Soft armor has its missing rung back.** Sewn aramid and UHMWPE packages now
  use 3.0/5.5/7.6 mm and 2.7/5.0/7.0 mm for classes 0/1/2 respectively. Br2 is the
  ceiling for both sewn packages and pressed fibre shells; pressing a helmet shell
  does not buy a fictional extra class. Zhuk-3 and Zhuk-6 built-in packages use
  their passport value of Br1 and 5.5 mm aramid, while the plates still distinguish
  the variants.
- **Class-zero armor can be inspected and can stop fragments.** EFT normally
  skips the repair, buff and armor components when an item's class is zero. PLATE
  restores those components only for durable items that actually declare protected
  zones. Galvion Caiman Hybrid, Tac-Kek, PSh-97 and other class-zero helmets no
  longer open a blank `blablabla` inspection window, and their armor enters the hit
  pipeline normally.
- **Your cap is not secretly Dyneema.** Hats, caps and bandanas share EFT's armor
  template type but declare no protected zones. They are now left alone instead of
  receiving class 0, UHMWPE and armor components. The SSh-68's anti-fragment shell
  is likewise pinned to its actual 1.8 mm steel construction rather than borrowing
  a nonexistent generic class-zero steel rung.
- **Small data fixes:** Fence now accepts plates below class 3, and the shower
  locker is treated as thin sheet metal rather than concrete.

### 1.3.2

Barrel release. If you run weapon packs, most of their barrels have been firing
with the ballistics of something else entirely, and two vanilla guns were paying
for figures that were simply wrong. No wound, armour or blood formula moved.

- **Weapon-pack barrels are barrels again.** PLATE recognised a barrel by its
  internal name starting with `barrel_`, which is true of every vanilla item and
  of nothing a weapon pack registers: packs clone through WTT's item service,
  which renames the clone after whatever the locale calls it. So every modded
  barrel in the game failed the test, fell into the muzzle-device branch and was
  clamped to 2%, the value meant for a brake. One install had 89 of them like
  that. An 8.5 inch .300 Blackout was firing with the numbers of a 16 inch one and
  nothing on screen said so. A barrel is now identified from the item database
  instead: its class, the slots that list it, and the two properties only barrels
  carry. Lengths and calibres are read in whatever form the pack wrote them,
  millimetres or inches, ".300 Blackout" or ".338 Lapua", including the Cyrillic
  x one Russian pack puts in an otherwise Latin name.
- **The MP5SD stops firing supersonic.** Its ported 146 mm barrel exists as no
  item at all; it is part of the upper receiver, so the receiver was being treated
  as a muzzle device and clamped from -33% to -2%. The SD was quietly handed back
  the velocity its gas ports exist to remove. Parts with a barrel built into them
  are now recognised by where they sit in the weapon and take a measured figure:
  H&K quote 285 m/s, against roughly 370 for the same ball out of a pistol barrel.
- **A gun is what it is built as, not what the pack calls it.** The item sold as a
  Century Arms Draco has no model of its own and wears the vanilla AKS-74U, which
  makes it that carbine rebarreled for 7.62x39 rather than the 12.25 inch Romanian
  rifle it borrowed the name from. Where a pack does ship its own model, the gun
  is the one it claims to be and gets that gun's published barrel. Thirteen
  weapons the popular packs add are now in the reference book with the figure each
  one comes from: AK-15, AK-12K, AK-308, PPK-20, VPO-185, the Draco, the SAK-21,
  both Beretta Storms, the Thompson, the Saigas and the AS-1 and AS-2 bullpups.
  An AK-12K is not an AK-12, so it carries its own 290 mm rather than the longer
  rifle's 415.
- **Every Desert Eagle gets 13% of its muzzle velocity back.** The .50 AE was
  referenced against a 400 mm barrel. Nothing chambered for it has one. It is a
  Desert Eagle round, 5 and 6 inch, and the game's own 440 to 465 m/s is the 6
  inch figure, so the 6 inch guns sit at 0% where they belong and the 5 inch at
  -4%, which is the real difference between the two.
- **The Five-seveN is no longer punished for not being a P90.** Its velocity
  constant was derived from case capacity, a rule of thumb that breaks on a small
  bottlenecked case at high pressure: it put the pistol 24% below the P90 where FN
  publish 9%. Refitted to FN's own pair, the pistol reads -9.1% and the 16 inch
  barrel +3.0% instead of +10.2%.
- **Nothing unrecognised is clamped any more.** The clamp now needs positive
  evidence that a part is a muzzle device. Anything the database cannot place
  keeps the modifier it shipped with and is listed in
  `user/mods/PLATE/plate-barrel-report.md`, which also says how each barrel was
  identified. A barrel mistaken for a brake is invisible in a raid; an
  unrecognised handguard is one line in a file.
- `ammo-reference.jsonc` moves to version 16 and is rewritten once, with your
  previous copy kept beside it as `.v15.bak`. Two shipped figures were corrected
  rather than added, and the per-entry merge cannot deliver a correction.

### 1.3.1

Compatibility release for SPT 4.1.3. Nothing in the physical model changed —
no formula, constant or calibration anchor moved.

- **The server starts again on SPT 4.1.3.** 4.1.3 photographs the item database
  just before it loads profiles and refuses to start if anything was added
  afterwards: an item registered that late is an item the profiles already read
  cannot resolve. PLATE built its nine grenade-fragment templates at the very end
  of loading, so every 4.1.3 server carrying the mod died on startup with
  `DatabaseModifiedAfterCutoffException`. The fragments are now registered before
  the cutoff, in the same early pass that registers the blood bag, while the pass
  that gives them their prototype numbers still runs last and still has the final
  word over other mods. Nothing about the fragments themselves changed. If a
  grenade is added by another mod after that point it keeps its vanilla shrapnel
  and says so in the log, rather than taking the server down; and should a future
  SPT move the cutoff again, PLATE loses its own items with an explanation instead
  of killing the process.
- **Your edits to `ammo-reference.jsonc` survive a restart.** The version the mod
  ships was written down twice — once in code, once in the book itself — and the
  two had drifted apart, so every single server start decided the file was out of
  date, copied it to a `.bak` and rewrote it. Hand-corrected figures lasted until
  the next launch, and the backup holding them was overwritten by the launch after
  that. There is one number now, the one in the book. Existing installs get one
  final rewrite to bring the file's label up to date; the contents are already the
  shipped ones, since that is what the bug had been doing all along.

### 1.3.0

- **The wound now survives the vanilla armour call.** The game zeroes the body
  damage of any hit that pierced an armor-plate collider — by vanilla design the
  flesh colliders behind the plate were supposed to deal it, and by vanilla
  geometry those hits arrive at their back faces and are discarded wholesale. In
  PLATE the full wound rides on that very hit, so a bot in a plate carrier could
  soak ten .338 rounds through the chest while his heart was being declared
  destroyed in the log, over and over, to no effect. The wound is now restored
  after the vanilla armour call — a pierced plate kills the way the model always
  said it did. The same restore removes vanilla's hidden damage cut on soft-armor
  penetrations. This is the headline fix of the release: hard-plate targets
  stopped being bullet sponges.
- **The breath can be knocked out of you now — see the new entry under Blood and
  trauma.** Winded: a heavy torso impact, blocked or not, drains stamina and
  locks its recovery in proportion to the blow. On for everyone by default, with
  per-side switches and your own in section 7. The optional bot *disorientation*
  on a full-severity blow (fall back + blind fire around the shooter's last seen
  spot) ships off by default.
- **A blood bag in the stash no longer marks the profile invalid.** SPT 4.1.2
  started validating every profile against the item database at server startup,
  before mods finish loading; PLATE registered its transfusion kit late, so a bag
  brought home from a raid tripped the check on the next server start. The item
  now registers before profiles are read. The invalid flag was never written to
  disk — profiles heal on their own once the fixed server runs.
- **The journal names the shooter and stopped repeating BSG's leftover labels.**
  Every hit line now opens with who fired and from what. Item names come from the
  templates' internal `_name` instead of the display field cloned items inherit
  from their donors — 108 of 199 vanilla cartridges carried someone else's name
  there (every 12x70 slug read "buckshot", the whole 5.7x28 line read "M855",
  every .50 AE read "9x19 PSO"), which had made more than one field report
  unsolvable. Wounds the engine throws away (back-face hits) are called out with
  a `!` marker instead of vanishing silently.
- **Deaths are counted once.** The game calls the kill routine twice per death;
  the journal used to print two DEAD lines and the wounds-versus-blood-loss
  statistics counted both. Deduplicated.
- **F12 descriptions say what the knob does** — derivations, calibration stories
  and vanilla internals moved out to MODEL.md where they belong.

- **The hardness term now decides what happened to the core, not just who is
  harder.** One clamped curve used to price every core-versus-plate meeting, and
  three published vest passports refuted it with errors in both directions at
  once. The term now branches on the core's fate: a quenched core arrives rigid
  and keeps the old physics untouched; a soft core is crushed on the face when
  the impact is fast enough (Taylor's rigidity criterion, two-material form —
  the same mild steel that punches titanium at pistol speed dies on it out of a
  rifle); a carbide core cracks, but only against a face hard enough to crack
  it. What you will meet in raids:
  - the 6B23 stops the 7N24 BS its certificate lists — tungsten carbide
    shatters on the panel's ultra-hard 44S steel — while the same round still
    goes through titanium, which is too soft to break it;
  - the 6B3TM behaves like its own passport: holds the old mild-core PS,
    pierced by the SVD through the chest;
  - deformable-tipped rounds (M855 and kin) fare a little better against very
    hard thin steel than before — a 40 HRC tip is not a punch, but it is not
    worth the old flat 2.08x credit to the plate either;
  - lead against titanium is credited at 1.79x instead of the 2.08x ceiling.
  Every constant of the new branch is pinned by a window the test corpus closes
  from both sides, and an independent measurement arrived after the fact: TNO's
  PASS 2024 paper shows a 30 HRC fragment simulator deforming above ~550 m/s
  and penetrating 86 m/s *worse* than the same projectile hardened to 60 HRC —
  a projectile that dies on the face is easier to stop, which is this branch
  measured by someone else.
- **The reference book grew six versions of armour and ammunition data** (8
  through 13), and most of it is visible on a card or at a plate:
  - **both PS cartridges are the modernised loads their index has meant since
    1989.** The 5.45 PS and the 7.62x39 PS have carried heat-treated cores
    under an unchanged GRAU index for decades, and the book now reads them as
    the cartridge actually in service — which moves both their card numbers
    and what they do to a plate.
  - **cards that name a GRAU index their round is not are corrected** in the
    item description, across every localisation — the index is written with a
    Latin N, a Cyrillic Н or a Latin H depending on the language, and all
    three spellings are handled.
  - **the 7.62x39 MAI AP is modelled as what its own description says it is**:
    a sabot round carrying a tungsten carbide penetrator — 2.0 g and 2.8 mm of
    carbide at 1300 HV, not 7.9 g of full-calibre bullet. The card weighs the
    sabot that never arrives at the target; the book weighs what flies.
  - **Russian steel panels carry their own alloy.** A 6B23 back panel is NII
    Stali's 44S at a published 2000+ MPa yield, not the generic AR500 figures
    the game's one steel material used to hand every plate. The panel now
    clears its certificate on its own steel.
  - **the ceramic lines sit on the backing they are built on**: alumina over
    UHMWPE instead of a defaulted aramid, and a stitched fabric screen counts
    only the fibre it actually holds (0.44 by volume) rather than being read
    as a solid laminate.
  - **the old Soviet vests got real constructions**: the 6B2 and the 6B3TM
    back at 1.25 mm of VT-14 titanium, the 6B3TM chest at 6.5 mm of VT-23,
    the 6B5-15 at 13 mm of boron carbide tiles, the 6B5-16 at 6.5 mm of
    titanium — each over its 30-layer fabric screen.
- **Ceramic plates read about 3% weaker in velocity.** The brittle constant
  outlived its own derivation when the backing data above improved, and is
  re-derived at 0.98 under the criterion the certificates are actually
  enforced at, with the Бр4 Granit binding. The recorded ceramic allowances
  were re-measured at the same time — up to 13% of stale headroom had
  accumulated inside them. The titanium Бр4 class rung re-solved from 11.2 to
  11.5 mm under the corrected PS.
- **Bone fractures actually roll now.** The limb segment a bullet struck was
  lost in transit to the health code, so over a measured raid of 1625 limb hits
  the fracture roll fired exactly zero times. The segment is now read off the
  collider the ballistics actually hit. With the roll alive, the rest of the
  fracture arc landed too: a blacked-out limb can break (vanilla refuses — it
  reads "blacked" as "gone"), a bot with a broken leg stays on the ground
  instead of standing up and falling over every other step (let up only to
  throw a grenade; a splint lifts the ban), and a surgical kit sets the bone in
  the limb it rebuilds. All toggleable, chances per segment in config.
- **Plates wear by what the hit did to them, not by what they ate.** The
  published multi-hit record splits by material, and the mod now follows it:
  - steel and titanium do not wear at all unless the hit bites past half the
    plate's thickness — real armour steel has taken repeated AP hits on the
    same spot without losing resistance, and the "gong" is now true in game;
    your plate carrier stops being a consumable against pistol fire;
  - a bullet that flattened on the face digs far shallower than a hard core at
    the same speed, so a magazine of soft-point rifle ball point-blank dents a
    steel panel instead of eating it — while ball arriving near the plate's
    limit still pays almost full price;
  - UHMWPE and aramid pay durability only when actually penetrated — published
    panels *gain* ballistic limit over an eight-shot test rather than losing
    it;
  - ceramic keeps paying for every stop with the energy it absorbed, which
    lands exactly in the certified budgets: roughly 2–4 full-power rifle stops,
    5–10 intermediate, 10–20 pistol.

- **Nothing about the physics changed.** No formula, constant or calibration anchor
  moved in this release. It is the blood readout and the settings around it.
- **The blood indicator is a panel instead of a text label.** Up to 1.0.0 the volume
  was a line of text pinned to the bottom-left corner — `BP 100%` — in a font that
  was not the game's, at a size that did not follow your resolution, ignoring
  anything you might have wanted to do about where it sat. It is now a proper
  interface element: a drop, the volume, the ATLS tier, and the loss rate on a
  second line while blood is actually leaving. It uses the game's own font and
  scales with the screen, so the same position lands in the same place at any
  resolution.
- **New F12 section, "8. HUD".** *Show HUD* moved here from "3. Blood & trauma",
  where it was called *Blood HUD*; if you had switched it off, it stays off. New
  next to it:
  - *Horizontal offset* / *Vertical offset* / *Scale* — where the panel sits and how
    big it is, applied live while you drag them.
  - *Units* — millilitres (`4500/5000 ml`) or percent (`90%`).
  - *Range* — what zero means. *FullVolume* counts the whole body, so the reading
    never approaches zero because death arrives around half of it. *UsableVolume*
    counts only the blood that can be lost: zero is the death point and a healthy
    body reads `2500 ml` or `100%`.
  - *Blood loss rate* (on) — the second line, in ml/s.
  - *Time estimate* (**off**) — seconds remaining to the next tier, or to bleeding
    out at tier 3. Deliberately not on by default; the reasoning is under
    [Quality of life](#quality-of-life) and in the description in F12. If you had it
    on from the day it appeared, it switches off on first launch — it never shipped
    in a release before this one.
  - In the config file next to the mod, for people who want them: the hue and
    saturation of the drop, the canvas sorting order, the gap between the lines, how
    often the second line refreshes, and a font override.
- **The panel now arrives with the vanilla HUD**, not several seconds earlier on the
  deploy screen while you are still waiting for your character.

### 1.0.0

- **SPT 4.1.1 only.** Both halves were rebuilt against 4.1 and neither will load on
  4.0: the server compares the `SPTarkov.Server.Core` version a mod was built against
  with its own and refuses a mismatch, and the client references game types that 4.0
  did not have under those names. Stay on 0.10.0 if you are staying on SPT 4.0.
  The server half now targets net10, so building from source needs the .NET 10 SDK.
- **Nothing about the physics changed.** No formula, constant or calibration anchor
  moved in this release — the same wound channel, the same ballistic limit, the same
  blood model, addressed through 4.1's names and APIs. If a number in a raid looks
  different from 0.10.0, that is a bug in the port, not a rebalance.
- Installation path moved with the server: the server half now goes to
  `<SPT>\SPT_Runtime\user\mods\PLATE\` instead of `<SPT>\SPT\user\mods\PLATE\`.
- **New F12 section, "7. Player Survivability".** Everything that decides how long
  you last, in one place. Three of the switches below are new and deliberately
  override the model for players who want to survive a raid the physics would have
  ended; the fourth applies to bots too and lives with the rest of the trauma rules
  in section 3. None is on by default, and at their defaults nothing behaves
  differently from before. Five knobs that already existed moved into the new section:
  *Death from bleeding: Player*, *Internal bleeding: Player*, *Bleed rate: Player* and
  *Fracture collapse: Player* from "3. Blood & trauma", and *Damage scale: Player*
  from "2. Ballistics". Their PMC and Scav halves stayed behind. If you had tuned any
  of them, your value is carried across on first launch, not reset.
  - *Prevent death* (off) — hits can no longer kill you: your head and thorax never
    black out and each keeps at least 1 HP, including damage spilling into them from
    a destroyed limb. Parts still take damage, limbs still black out, bleedings and
    fractures still happen. Death from blood loss is not covered — that has its own
    switch, "Death from bleeding: Player", so turn both off to be fully unkillable.
  - *Limb hits can kill* (on, in section 3 — it applies to bots too) — vanilla spills
    the excess damage from a destroyed arm or leg over the surviving parts, which is
    how shot-off legs kill. Turn it off and limbs stop being a route to death for
    anyone: they still take damage, black out, bleed and cripple, but nothing carries
    over into the torso or head.
  - *Bleeding chance on hits to you* (1.0) — scales the chance a hit on you starts a
    bleeding, heavy, light and internal alike. At 0 you never bleed from being shot.
    Bots are unaffected.
  - *Critical organ hits on you* (on) — off, hits to your heart, liver, spinal cord,
    brain, jaw and neck deposit ordinary flesh damage with no lethality and no vital
    multiplier. An opened organ still bleeds; that is the chance above, not this.

### 0.10.0

- **The body now has an inside.** The hitboxes the game already ships are read as
  anatomy: the middle third of the upper chest is the heart and the great vessels,
  the right third of the lower chest is the liver, the thin spine collider is the
  cord — worked out at the moment of the hit, so the liver stays on the target's
  own right whichever way they face. A channel deep enough through the heart or
  across the cord kills, delivered as ordinary damage the kill feed and other mods
  understand; the stretch cavity of a rifle round can stop a heart the bullet
  itself missed; an opened liver or torn great vessel bleeds internally, beyond
  any bandage. Full account in the "Anatomy" section above.
- **Rifle bullets tumble.** A long bullet cuts a narrow channel until it turns
  broadside, then a wide one, and where it turns — if it is still fast enough —
  its deformable share breaks up. The vanilla `FragmentationChance` field takes
  no part in the formulas any more: M193 and M855 fragment because of what they
  are made of, monoliths and pistol rounds do not. Bullet length is derived from
  mass and calibre, and lands on the measured lengths of M80 and M855 to a tenth
  of a millimetre.
- **No two hits are the same wound.** Where the bullet turns, how dense the
  tissue is and where exactly the organs sit are drawn once per shot; whatever
  continues past the first body part inherits the draw, so a bullet that turned
  in an arm arrives in the chest already broadside.
- **How a wound bleeds is decided by what it cut.** The per-cartridge bleed
  chance is overwritten on every hit by geometry: the plane the channel swept
  through the flesh times the vessels that actually run there — torso, junction
  (neck, groin, shoulder), limb and head each carry their own vessel density.
- **The damage scale is re-anchored from vanilla parity to combat mortality:**
  about 2.3 rifle hits to the torso to incapacitation, ~37 HP a hit
  (`WoundVolumePerHp` 710 → 381, `TcEnergyPerHp` 28 → 74). Heavy slow bullets
  gain relative to light fast ones; expect every damage number to move.
- **Armour wear is a place, not a percentage.** The smooth durability discount
  (`DurabilityFloor`, `DegradeFloor`, per-material `DegradeMult`) is retired. A
  worn plate is intact where nothing hit it and broken where something did: the
  chance a hit finds a damaged spot equals the missing durability, and a found
  spot loses thickness by a per-material law — ceramic struck twice in the same
  place is rubble, steel keeps three quarters, an aramid pack barely notices.
  Repeat hits into remembered impact points are resolved by geometry, no dice.
- **Ductile metal now fails two ways, chosen by its metallurgy.** Shear plugging
  (work grows with thickness squared) versus ductile hole growth (linear in
  thickness) — a property of the alloy on record, not whichever mechanism is
  cheaper; the mass doing the work against a metal plate is the core plus the 5%
  of the jacket that rides it through (Forrestal's measurement). The mechanism
  constants are re-derived from published ladders rather than hand-set:
  `DuctileK` 4.40 → 2.64, `BrittleK` 0.75 → 1.04, `FibrousK` 27.5 → 28.8, new
  `HoleGrowthK` 6.60.
- **The armour reference book records constructions, not solved numbers.**
  Ceramic composite plates are split into their real face and backing (a SAPI is
  ~9 mm of silicon carbide on ~12 mm of UHMWPE, not 21 mm of "ceramic"); class
  ladder steps point at a real certified product where one exists, and the rest
  are re-solved against what a certificate actually demands — zero penetrations
  out of five, which puts the required V50 about 9% over the test velocity.
  Every material strength in the book now names its source document.
- **A fabric pack no longer quietly deletes half the bullet.** Stripping the
  jacket off a bullet takes a hard edge; a sewn aramid pack has none, so what
  comes through it is the whole bullet, not a bare core. The same vest was
  previously being credited with removing half the incoming energy.
- **The raid-end journal audits the model against the literature it stands on:**
  a table of organ-zone encounters, and where the blood actually went — deaths
  from wounds versus bleed-outs against the measured 35/52 split, and blood loss
  by body region against the measured 67/19/13 distribution.
- **A hard plate no longer gets an unearned bonus against a soft bullet.** The
  hardness term — how much a plate is worth for being harder than the core hitting
  it — was clamped at 4.5x, and that clamp stood on two computed figures rather than
  on anything measured: the steel pistol plates it was anchored to have their
  thickness *solved by this same model*, so any clamp value looked confirmed. It has
  been re-derived against the one published certificate where a soft core meets a
  hard plate — a quarter-inch AR500 plate against six shots of M80 ball — which puts
  it at 2.08. Consequences in a raid: ball and hollow-point ammunition now does to
  steel and titanium plates roughly what its energy says it should. A .50 BMG no
  longer bounces off a 6.5 mm titanium class-4 plate carrying seven times the energy
  that plate is certified against; pistol rounds against thin steel are unchanged,
  because the two steel pistol plates were re-solved at the new clamp (1.3 → 1.9 mm
  and 1.7 → 2.5 mm) and still stop exactly what their class says.
- The hit log now records the impact angle on every armour line, and flags when the
  grazing floor rather than the geometry set it. Angle moves a ballistic limit
  harder than any constant in the model — 70° costs a plate three times its
  thickness — and it was the one input a raid log could not show.
- **Soft armor no longer claims a class its fabric cannot reach.** The aramid
  packages built into vests ship stamped class 3 — 125 of them, from the Fort
  Redut-M to the IOTV Gen4 — and a sewn package tops out at 2; the same rule takes
  polycarbonate visors down from 4 and a development balaclava down from 10.
  They already behaved like the packages they are, because the construction was
  read at the ceiling; now the class on the item says so too, which also stops the
  anti-fragment threshold being computed off a rating the fabric does not have.
  Plates keep their class, and so does a rifle-rated applique like the Gentex SLAAP.
- Retired the `GostArmor` module switch. It was a stub that never did anything, and
  what it promised is now part of the armour normalizer.
- **A destroyed arm or leg now bleeds externally instead of internally.** It used
  to open a permanent internal bleed, which put a femoral or brachial wound —
  the textbook indication for a tourniquet, and what a hemostatic is carried
  for — beyond the reach of every item that exists to treat it. Black out a leg,
  patch it, and you were still on a countdown to bleeding out with nothing you
  could do about it. The wound is still severe; it is now treatable. A destroyed
  abdomen is unchanged and still internal.
- Behind-armor trauma only causes internal bleeding on the torso and head. Soft
  armor over an arm bruises muscle; it does not tear anything into a cavity.
- Retired the "Leg destroyed bleed" and "Arm destroyed bleed" settings — those
  wounds now use the ordinary heavy-bleed rates for a leg and an arm.
- The event journal names the victim on every hit line, and every internal bleed
  is recorded with the zone that opened it. Anonymous hit lines in a raid full of
  parallel fights read as yours when they belong to someone across the map.

### 0.9.5

- Damage scale is now set separately for you, PMC bots and Savage-side NPCs.
  An existing setting carries over into all three.
- New bleed rate multiplier (0-10), also per side: scales every bleed, external
  and internal. 0 makes bleeding cosmetic for that side.
- The event journal header lists the settings that differ from their defaults.

### 0.9.4

- Surgical kits (CMS, Surv12) now close the bleedings on the limb they repair.
  Toggleable.
- Internal bleeding — the kind no field medicine can close, from destroyed limbs,
  behind-armor trauma and blast — can now be switched off, separately for you, PMC
  bots and Savage-side NPCs.

### 0.9.3

- Fixed: medical items could not be used in raid on 0.9.2.
- The hook report in the event journal no longer lists active hooks as inactive.
- Added a test suite over the patch layer, validated against the installed game
  assemblies without launching the game (`pwsh -File build/test.ps1`).

### 0.9.2

Withdrawn — superseded by 0.9.3.

- Fixed: the event journal was only written when the debug overlay was enabled.
  It now runs independently, and its setting moved out of the overlay section.
- The journal is written next to the plugin rather than to a fixed folder name,
  so it works regardless of where the plugin is installed or how the folder is
  capitalised. Write failures name the path.
- Added hook telemetry: each hook reports whether it attached and how often it
  ran, summarised in the journal at raid end.

### 0.9.1

- Fixed: the blood transfusion kit had no effect in raid.
- Hooks that fail to attach are now reported at startup instead of passing
  quietly.
- Server startup logs one summary line; per-module detail moved to debug level.

### 0.9.0

- First public release.

## References

The models are built on published, publicly available work rather than on
hand-tuned game feel. The principal sources:

- **ATLS (Advanced Trauma Life Support)**, American College of Surgeons — the
  classification of hemorrhagic shock into four classes by volume lost, with the
  symptom progression for each. Basis of the blood-loss stages.
- **Guyton & Hall**, *Textbook of Medical Physiology*, 12th ed., ch. 24 and 36;
  **Magder**, *Crit Care* 2016 and 2022 — the stressed volume, venous return, the
  reflexes, the clot. Basis of the circulation model.
- **Kheirabadi et al.**, *J Vasc Surg* 2009; **Acheson et al.**, *J Trauma* 2005;
  **Holcomb et al.**, *J Trauma* 1999 — measured arterial, iliac and liver bleeding
  rates and times.
- **Bickell et al.**, *NEJM* 1994 and the swine aortotomy studies; **Stern et al.**,
  *Acad Emerg Med* 1995 — clotting at low pressure, rebleeding at 80 mmHg.
- **Dunham et al.**, *Crit Care Med* 1991; **Rixen & Siegel**, *Crit Care* 2005 —
  the oxygen debt and its LD50. **Brohi et al.**, *Ann Surg* 2007 — acute traumatic
  coagulopathy.
- **Gordon et al.**, *2012 Anthropometric Survey of U.S. Army Personnel* (ANSUR II)
  — the body mass.
- **Fackler**, wound ballistics — the permanent crush cavity versus temporary
  stretch cavity distinction and the velocity boundary above which stretch
  becomes destructive. Basis of the wound channel model.
- **AIS (Abbreviated Injury Scale)** and the **Injury Severity Score** that squares
  it — ordinal severities per organ, which is why the zone multipliers are ratios
  of squares rather than of the grades themselves. Basis of the organ severities.
- **Eastridge et al.**, *Journal of Trauma* 73:S431 (2012) — 4,596 combat
  fatalities: the anatomical list of injuries incompatible with life, the split
  between deaths at the moment of wounding and deaths over the following minutes,
  and where on the body the potentially survivable bleeding came from. Basis of
  the fatal-zone list and of the balance the blood model is checked against.
- **Sturdivan, Viano & Champion**, *Journal of Trauma* (2004) — the Blunt
  Criterion and injury-risk curves for blunt and ballistic chest impact; with
  the blunt ballistic impact research from **Wayne State University** (Bir,
  Viano) that validated it. Basis of behind-armor blunt trauma.
- **Clinical literature on behind-armor blunt trauma** in military medicine,
  together with the backface-deformation limits used in armor certification —
  basis of the injury spectrum behind a plate that held.
- **GOST body-armor protection classes** and their certification test rounds —
  basis of the armor penetration thresholds.
- **Ordnance gelatin test data** (the standard 10% tissue simulant) — used to
  calibrate penetration depth.
- **Hatcher**, *Hatcher's Notebook* — penetration of small-arms bullets in
  seasoned white pine, the ladder the bulk-material law for the environment is
  checked against.
- **Poncelet**, and the cavity-expansion literature after him — resistance as a
  static strength term plus an inertial one, and the confinement factor on the
  static term. Basis of how anything with substance is crossed.
- **Forrestal & Altman**; **Forrestal, Frew, Hanchak & Brar**, *International
  Journal of Impact Engineering* (1994-96) — concrete's resistance to a
  penetrating projectile, fitted across concrete strengths from 14 to 97 MPa and
  striking velocities from 250 to 800 m/s. With the **NDRC penetration formulae**
  for the perforation limit standing above it, because a wall's free rear face
  scabs off ahead of the bullet. Basis of concrete and brick.
- **Haag & Haag**, *Shooting Incident Reconstruction* — critical ricochet angles
  and velocity retention off concrete, asphalt and sheet metal, the departure
  angle being shallower than the arrival, and the deflection of a handgun bullet
  through a wooden door. With **Kneubuehl** on ricochet off water. Basis of the
  ricochet and deflection models.
- **Open-source prototype specifications** — service manuals and public
  reference works for shell loads, pellet counts, grenade fragment mass and
  velocity, and explosive charge weights; plus the cube-root scaling law for
  blast effect.

Where reality is documented, PLATE follows it. Where a value had to be chosen to
fit the game (health pools, time scale), it is a config entry rather than a
hidden constant.
