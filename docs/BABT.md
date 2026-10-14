# BABT mechanical model: implementation and validation

Select **BABT model** in F12's regular Ballistics section. **Extended** is the
default and enables the transfer path described below. **Simple** keeps the
established stopped-round injury model as the compatibility choice. The separate
**BABT enabled** switch controls either mode. The selection applies to subsequent
hits without a restart.

Body hit markers show `F` (wound HP), `B` (blunt HP) and `A` (armor durability
points lost across the hit's layers). The health method's return value is the
actual total health loss, including overflow; zero remains zero. Extended's
wound/BABT contributions are allocated proportionally to that final total for
display, including health multipliers and remaining-health limits. This split
is display attribution, not two separately measured health losses. Armor loss
is measured after PLATE's durability correction and is not added to health loss.
The armor accumulator belongs to the synchronous shot scope, including nested
shots, and is consumed once by the matching victim/collider's marker.

Marker follow-up, 2026-09-05: Release client tests passed 653/653 and the solution
build succeeded. Client and server were deployed to `D:\Games\SPT_4.1.3`; both
installed DLL SHA-256 hashes match the build outputs. Previous DLLs and relevant
configuration were backed up under `dist/deploy-backups/20260905-200214-babt-markers`.
This verifies installation, not live marker appearance or Unity hook execution.

The active transfer path extends the existing penetration model with a reduced
armor/body response. Both stopped and penetrating hits can produce blunt injury.
The separate projectile-contact research solver remains available for explicit
reference scenarios. Neither entry point establishes experimentally validated
back-face deformation for an individual armor product. A numerical conservation
test is not a ballistic test of that product.

## Resolved impact and penetrating hits

`PhysicalArmorDecision` remains responsible for penetration. BABT consumes its
actual incoming and outgoing mass, diameter, velocity and expansion state, armor
construction, angle, local wear, core fate and penetration-work audit values.
It does not run another ballistic-limit decision or subtract the penetration
work a second time.

For each actually visited armor component, in SI units,

```
E_in = m_in*v_in^2/2
E_out = m_out*v_out^2/2 + sum(m_secondary*v_secondary^2/2)
E_deposited = E_in - E_out
J = m_in*v_in_normal - m_out*v_out_normal
  - sum(m_secondary*v_secondary_normal)
```

The secondary inventory is explicit. Material retained in the armor belongs to
deposited energy; material leaving the system carries energy away. In particular,
`ArmorExit.JacketEnergyJ` is an audit quantity for retained projectile material,
not another debit on top of the actual input/output energy difference.

Successive primary states must match: `out[n] == in[n+1]`. The chain therefore
telescopes from its first incoming projectile to its final residual projectile.
One aggregate impulse excites the surviving armor assembly, followed by one body
response. Adding independent body responses for every layer would spend the
shared body response repeatedly.

## Impulse-to-motion reduction

The transfer path does not invent a second projectile contact force history. It
uses an instantaneous impulse approximation on the construction's two panel
coordinates, which depend on what the construction is (`BabtModel.KinematicsOf`).

**Rigid constructions** (any metal, brittle or bonded-laminate layer) translate
and bend in one retained mode, the simply-supported `sin(πx/a)·sin(πy/b)` made
momentum-free against the translation by subtracting its mean:

```
psi' = psi - 4/pi^2                        mean of sin·sin over the span
mu = (1/4 - 16/pi^4) * M                   generalised mass of psi'
phi' = phi - 4/pi^2                        shape value at the hit, less the mean
V = J/M                                    translation
q_dot = phi'*J/mu                          mode
E_seed = J^2/(2*M) + mu*q_dot^2/2
E_seed <= min(E_deposited, J^2/(2*m_zone))  the mode cannot hold more than the
                                            local zone carried beyond translation
E_unresolved = E_deposited - E_seed
```

The surface at the hit moves at `V + phi'*q_dot`; past the mean of the shape
(`phi < 4/pi^2`) the mode runs backward and the plate rocks. `m_zone` is the
stack under the bulge zone `pi*r^2` of the impact spot (each component's areal
mass times the zone's share of its area), less the known ejecta, plus the
retained projectile; the kinetic energy it carried beyond the translation that
the retained mode does not take radiated into modes the reduction does not keep,
and is unresolved dissipation. A zone that was not resolved is the whole panel
and caps nothing.

**Woven packages** (soft layers only) have no bending stiffness; their local zone
is a cone that carries the whole impulse and grows as it deepens:

```
m_fabric(q) = min((M - m_p)/3, max(m_zone - m_p, rho_A*pi*(r_0 + q*tan(alpha))^2))
m_c(t)      = max over the run so far of m_fabric(q) + m_p      (state: never shrinks)
v_c = J/m_c(0),  v_rest = 0
E_seed = J^2/(2*m_c(0))
m_c*a_c = F_surface - F_membrane                    forces on the cone it has now
per step, dm = m_c(new) - m_c(old) > 0:             inelastic merge of fabric at v_rest
  v_c' = (m_c*v_c + dm*v_rest)/(m_c + dm)           momentum kept exactly
  E_accretion += m_c*dm/(m_c + dm) * (v_c - v_rest)^2 / 2
```

`rho_A` is the panel's areal mass (its fabric, without the round), `r_0` the
bulge radius, `alpha` the pad spread angle of the client config, `m_p` the
projectile the panel retained — it rides the cone's apex, is counted in `m_zone`
and `M`, and is not fabric; `(M - m_p)/3` is the generalised mass of the
paraboloid membrane mode `w = q(1 - r^2/R^2)`, at which the cone is the whole
panel's mode. The merge is exact for any increment, so accretion needs no step
bound of its own; the first-order error left is the split between the force step
and the merge, which the solver-independence tests bound. An accretion drag
`m_c_dot*q_dot` with the mass a function of depth was tried first: on the
rebound the cone shed the fabric it had taken up, and the energy of that fabric
left the ledger — a third of the seed on every pierced soft panel of a raid. A
cone too light to carry `J` within `E_deposited` is widened to the lightest one
that does, `m_c = J^2/(2*E_deposited)` (`BabtTransferModel.WidenedLocalMass` at
`phi = 1`, noted in the provenance); one that would have to exceed the cone's
cap (`BabtModel.ConeMassCapKg`) is refused. For either kinematics
`J^2/(2M) > E_deposited` — the whole panel translating cannot carry it — is
refused as before. Unresolved armor/projectile dissipation includes mechanisms
the existing model does not individually identify. It is not measured heat and
is not body work.

The earlier two-mass reduction — the footprint's mass on a spring of the whole
panel's first-mode stiffness — paired a mass of grams with a stiffness of tens of
MN/m: a mode of 100 kHz that no plate has, which set the explicit step below what
the workload ceiling could afford (nine refusals in one raid) and made the force
on the body a function of the footprint radius knob (×4.6 in body work between a
20 g and a 500 g zone).

The model then integrates panel motion, elastic/plastic deformation and contact
with the body, without reintroducing the incoming projectile energy. The full
ledger counts each store and dissipation once:

```
E_in = E_out + E_unresolved + K_all + U_all
     + W_plastic + W_brittle_fracture + W_dissipation
W_body_net = integral(F_panel_on_body * v_body, dt)
           = K_body + U_body_foundation + W_body_foundation_damping
```

`W_body_net` is a subset of that ledger, not an extra term to add to it. Returned
elastic energy reduces net body work. Interface/pad dissipation is separate from
work at the body surface. A stiff, massive plate can retain the large majority of
projectile energy in armor/projectile mechanisms while passing relatively little
mechanical energy to the body; a rifle or pistol caliber is not assigned a fixed
damage tier.

## Impact spot, pad and deformation injury

The modal factor `phi` of the reduction above is no longer a fixed centre hit.
The hit's position in the plate collider's own frame, over the collider box's
in-plane half extents, gives the retained shape's value at the hit:

```
phi = cos(pi*u/2) * cos(pi*v/2),   u, v in [-1, 1]
```

The body behind the spot is found by rays along the plate's **inward normal** (the
bulge's direction, not the projectile's) from the centre and four rim points of
the bulge footprint, against the victim's flesh colliders within 0.35 m. The
share of rays that meet flesh is the coupling `kappa`; the flesh met names the
body region. `kappa = 0` is a complete zero response, not a refusal. The
footprint radius is `r = d*calibres + h_stack*tan(alpha)` — bulge radius in
calibres and pad spread angle from the client config — and the prescribed body
contact area is `kappa*pi*r^2`. The tangential impulse is not delivered.

Soft panels behind the plate (woven packs of a material with a crush law in the
client config) form one equivalent pad in series: thicknesses add, moduli
combine in series, the weakest plateau and earliest densification govern. The
panel/body contact law becomes

```
F = k1*(s - s_crush)                     elastic, until F reaches F_plateau
F = F_plateau, s_crush advances          crush plateau: pad dissipation
F += K_contact*(s - eps_d*h)             densification, past eps_d*h
```

with elastic unloading from the crushed offset and no tension. Pad crush is a
dissipation term of the closed ledger (`PadDissipationJ`), counted once.

The pad is in series with the body's skin (`k12` of the body chain below), so
every branch of the law carries the same force as the skin does; a crushed-solid
pad leaves the skin alone to carry the rest. There is no numerical contact
stiffness: the earlier penalty spring (`100*K_foundation`) was the stiffest
element in the system, and the force, the work and the Viscous Criterion all
scaled with it — three decades of it moved the force on a .408 stop fifty times
and the work nine times, with no convergence in sight.

`BabtInjuryModel.Deformation` replaces the energy-per-HP adapter for a plate's
chain (a woven panel's cone is read against the witness below by
`BabtInjuryModel.Backface`). The solver
reports the Viscous Criterion `VC = max(v_body * x_body / D)`, the compression
fraction `C = x_body,max / D` (D = the region's configured depth) and the peak
force on the body (through the skin, what a pendulum's load cell reads), with
`x_body` the wall's deflection against the torso plus the skin's own
compression, what the pendulum's face measures against the spine. Thorax:
`AIS = 4 * max(VC/1.0, C/0.40)` (VC: Viano & Lau 1988, 25 % AIS 4+; C: Kroell et
al.). Abdomen: `AIS = 4 * max(VC/1.98, C/0.437, F/6730 N)`, the three criteria
Viano et al. (1989) correlated their lateral abdominal injuries with at a 25 %
chance of AIS 4+, force the best of them. Each is capped at the configured AIS
cap. `HP = k_HP * AIS^2`, the AIS squares the organ zones use. The existing
effects band (internal bleed, winded) is driven by `AIS/4` laid across
`BC1..BC2`. Net body work remains a ledger diagnostic. For penetration the blunt
HP is still added once at the final health call, after vanilla absorbed-damage
accounting. The pad laws (aramid 5 MPa / 2 MPa / 0.5, UHMWPE pack 8 MPa / 3 MPa /
0.4) are estimates to be replaced by measurements, and are marked so in their
provenance. The earlier abdominal criterion — a penalty spring's force divided
by an impactor face against a 300 kPa estimate — read every abdominal stop of a
raid as the cap, a 9x18 included.

Simple mode applies one blunt response per hit: with two or more layers in the
collision, the mean of the per-layer Sturdivan estimates, each from the energy
that layer actually met.

## Active construction and body estimates

The active resolver reads the established armor `Plates` and `Materials` payload.
Separate research profiles are optional. Product thickness, intrinsic backing,
material grade and soft-package packing retain their original provenance.
Effective flat spans, unmeasured boundary conditions and mechanical-property
substitutions are explicitly estimates. A nominal inventory footprint is not a
measurement of an armor plate's outline or curvature.

For retained structural-thickness fraction `f` from the existing local armor
wear model and net-section fraction `g = 1 - A_hole/A_panel`, the reduced laws are:

| Form | Undamaged law | Damage reduction |
|---|---|---|
| Isotropic metal or intact brittle face | `A=E*h/(1-nu^2)`, `D=E*h^3/[12*(1-nu^2)]` | Extensional `g*f`, bending `g*f^3`; isolated metal yield moment scales as `g*f^2` |
| Bonded fiber laminate | Effective laminate `A,D`, with bonded neutral-axis terms | Separate extensional and bending reductions; authored layer centers retained |
| Sewn or soft UD package | `A_s=(sigma_f/epsilon_f)*packing*orientation_share*h` and cubic membrane response | `A_s` scales as `g*f`; balanced fiber directions and secant stiffness are estimates |
| Failed ceramic face with backing | Failed face loses coherent elastic resistance; backing responds according to its own form and state | Retained fragments still contribute mass; no fictitious pristine ceramic spring |

Using penetration wear as structural degradation is itself a provisional
connection between models. It is not a measurement of remaining thickness, a
fracture mesh, a full laminate damage law or a dynamic ceramic constitutive model.
Mass therefore remains based on the original construction. Only explicitly
modeled outgoing armor mass is removed; retained projectile mass is added.
Supporting components use their own local state. A carrier's soft insert and a
plate's intrinsic backing are distinct components.

An initially coherent brittle face can also fail during a stopped-hit response.
For the supplied strain limit and the retained trial curvature,

```
z_effective = abs(z_layer_center - z_neutral) + f*h/2
q_failure = epsilon_failure / (curvature_factor*z_effective)
W_brittle_fracture = U_before(q_failure) - U_after(q_failure) >= 0
```

The time step is subdivided at this event. The surviving backing stiffness is
rebuilt at the current displacement and velocity; mass, momentum, plastic offsets
and prior body work remain in the same trajectory. The energy released by the
stiffness loss enters the fracture reservoir. This is an ideal-brittle reduction
using a supplied strain limit, not a prediction of crushing or fragment motion.

The runtime body is the lumped chain its impact corridors were fitted with:

```
panel surface --k12 (skin)--> m2 (wall) --[k23 bilinear || c23 comp/ext || kve23-cve23]--> m3 (torso, free)
F_body = k12 * s_skin                       the force the pendulum's load cell reads
x_body = (x2 - x3) + F_body/k12             what its face measures against the spine
```

- Thorax: Lobdell et al. (1973) as reproduced in the DOT AATD reports — `m2`
  0.45 kg, `k12` 281 kN/m, `k23` 26.3 kN/m doubling past 3.8 cm, `c23` 525 N·s/m
  in compression and 919 in extension, `kve23` 13.2 kN/m with `cve23` 180 N·s/m,
  `m3` 27.2 kg. The parameters were fitted to the Kroell 23.4 kg, 15.2 cm
  pendulum at 4.3–10 m/s ([Schneider et al. 1989, DOT HS 807 511](https://www.autosafetyresearch.org/Thor/Advanced%20ATD%20Thorax%20Interim%20Report%2C%20Schneider%2C%20Design%20Requirements%20%26%20Specifications%2C%20November%201989.pdf));
  BABT loading is a short-pulse extrapolation of them.
- Abdomen: the same chain reduced from the AATD idealized abdominal impact
  response (10 kg rigid 4 × 35 cm bar at 4.3, 6.7 and 12 m/s; Schneider 1989
  Table 12 and Fig. 46): a 1 kg wall (THUMS front flesh), the thorax skin, the
  [Trosseille et al.](https://pubmed.ncbi.nlm.nih.gov/17096219/) 12.9 kN/m stage
  stiffening 6.4-fold past 5 cm (the corridors' 0.83 kN/cm rise), and a
  309 N·s/m damper — the corridors' plateau force over impactor speed, the same
  number at all three speeds, so the plateau is viscous. No Maxwell branch.

`tests/PLATE.Server.Tests/BabtAnchorLadderTests.cs` drives each chain with the
pendulum its corridors came from — the thorax with the Kroell disc at 4.3 and
6.7 m/s against the union of the Melvin 1988a cadaver corridors and the Neathery
1974 muscle-adjusted ones (force 1.5–3.3 / 3.0–4.8 kN, total deflection 50–80 /
75–105 mm), the abdomen with the bar at 4.3, 6.7 and 12 m/s against Table 12's
plateau ± 2σ plus the drawn stiffening rise — and checks that a halved step and a
doubled resolution requirement move no criterion by more than a tenth. As
shipped: thorax 2.39 kN / 58 mm at 4.3 m/s and 3.96 kN / 88 mm at 6.7; abdomen
within the corridors at all three speeds.

There is no numerical contact stiffness anywhere in the chain. The construction
footprint is an estimated effective contact area; it picks the pad's crush law
and the footprint coupling, and the model does not resolve an evolving pressure
footprint: the profile is the 15 cm impactor's whatever the footprint. Head,
neck and limb injury responses retain the legacy path pending appropriate
regional models.

**The witness.** The chain is the body behind a plate — a load the width of the
pendulum's face. A woven panel's cone (Cone kinematics) is a few centimetres
wide, and its body is the rigid-plastic witness of the backface-signature
standard, `BodyProfile.WitnessYieldPressurePa > 0`:

```
p_y = m*g*h / V_cap(d),  V_cap = pi*d^2*(3R - d)/3     the calibration drop
r(q) = r_round + q*tan(alpha)                             the cone starts at the round
V(q) = pi*q*r(q)^2/3                                      the volume a deepening cone displaces
F_witness = p_y * dV/dq = p_y*pi*(r^2 + 2*q*r*tan(alpha))/3   while q >= q_crater and q_dot > 0, else 0
q_crater  = max q so far                                  the backface signature
rest: B <= face; what it carries into the face is the witness's (impulse, 1/2 m v^2)
E_witness += F_witness * dq                               plastic, into the ledger
m_c(0) >= J / v_arrival                                   the fabric cannot outrun the round
```

`m`, `R`, `h`, `d` are the book's `BabtWitness` (NIJ 0101.06 §7.3: 1 kg, 44.5 mm
sphere, 2 m, 19 mm dent → about 1.1 MPa). The witness charges its pressure per
volume displaced, so the generalised force on the apex is a third of the base
area at a fixed radius, not the whole of it. The cone's base is the round's own
radius (`projectileAreaM2` in `BabtConstructionResolver.TryResolveCoupling`), its
zone the fabric under the round plus the round the panel kept; the 2.5-calibre
bulge footprint and the pad spread stay a plate's. A cone the impulse would drive
faster than the round arrived is widened in the transfer to `J/v_arrival`. The
witness stores no energy and returns none; the momentum ledger closes on the
panel plus `FoundationImpulseNs`, the impulse the witness took (the panel bounces
off it on its membrane, so this can exceed the round's impulse). A witness takes
no pad. `BackfaceSignatureMm` and `WitnessDissipationJ` report it;
`ViscousCriterionMps` and the compression fraction stay zero.
`BabtInjuryModel.Backface` reads the depth linearly against `BABT: witness BFS at
AIS 1, mm` (29.2, the mean depth of the recreated field cases that bruised) and
`BABT: witness BFS at AIS 4, mm` (43.6, the mean of those with more, the
standard's 44 mm limit, a few per cent of lethality in Prather's goats).
`tests/PLATE.Server.Tests/BabtWitnessTests.cs` closes the drop on itself, fires
the standard's own shot (9 mm 8.0 g at 436 m/s on a 0.376 kg panel, the class-2
vests' areal mass → 34 mm, required inside 15–44), presses the raid's panels
(9x19 at 435 m/s on 0.376 kg → 29 mm; .45 ACP AP at 293 m/s on 0.339 kg →
35 mm; 5.45 at 197 m/s on 0.15 kg → 17 mm), checks both ledgers and the solver
independence.

The energy ledger is the acceptance of the transferred integration, and the step
is the solver's own choice from the stiffness bounds: when the ledger does not
close at that step — a cone of a gram taking up fabric at a few hundred metres a
second is first order in the step — the solver doubles its resolution and runs
again, up to three times within the caller's workload ceiling, and notes the
refinement in the provenance. A run that still does not close is refused as
before.

When a resolved impact cannot use the full mechanical reduction, the active
path delivers **zero** blunt injury and says why: the journal line reads
`BABT mechanical Extended refused: <reason>; zero BABT delivered`, and the raid
summary counts refusals by reason (`-- BABT refused: N (...)`). A stopped round
then keeps no blunt damage at all and a pierced one keeps its residual wound
unchanged. There is no estimate in between: the previous
`TRANSFER_ESTIMATE_FALLBACK`, which priced body work as projectile energy loss
times the vanilla `BluntThroughput`, stood two orders of magnitude above the
mechanics on the same plates (14–30 % of the energy loss against 0.1 %) and
inferred from a coefficient what the resolver is forbidden to infer. A refusal
is a defect with an address — a missing span, a region without a body profile,
an unmet acceptance criterion — and is fixed where it arises. Simple retains
the old injury scale.

Four refusals that used to be structural are closed by construction:

- **Integrated hard inserts** (the 6B5 ceramic and titanium fronts, the
  Kora-Kulon steel front, the UNTAR aluminium front) are vest components in a
  soft-armour pocket and now receive the pocket's estimated span for any
  supported form, not only for woven packs; their thickness and backing were
  already resolved, so the span gives them area and mass.
- **Chain continuity** is restored where it was lost. Layer n writes the
  projectile's velocity in single precision and layer n+1 reads it back; the
  round trip moved states by up to 5.7e-6 relative, and the aggregate's identity
  check is 1e-9. The incoming state of a following contact is now defined as the
  preceding outgoing state when they agree within 1e-5; a larger gap is a real
  break and is still refused.
- **Intermediate plugs** follow the primary. The existing armour model declares a
  plug co-moving with the primary, so it leaves the assembly when the primary
  leaves it, at the primary's final exit speed, and stays in the assembly with a
  stopped primary. Nothing is left `Unknown` on an ordinary chain.
- **The horizon is a minimum.** The configured duration is the least the
  integration runs; past it the run continues until panel/body work is stable
  by the acceptance criterion (no contact force, the free panel receding, four
  retained flexural periods without contact) and stops as soon as it is. The
  caller's step ceiling remains the hard bound and ends in
  `IncompleteTimeHorizon`. A pierced ceramic's thinned backing rings at a few
  hundred rad/s and needs 25–55 ms after its last contact; a whole plate
  settles in some 30 ms instead of being run to 50.

Numerical time steps are selected from an upper bound on tangent stiffness,
including membrane stiffening at the available seed energy, and the damping
stability bound of the linear dampers (the cone's accretion is an exact merge and
needs none). The configured step is a
maximum, not an instruction to skip resolution checks. With the retained mode on
its own generalised mass and the skin in place of a penalty spring, the stiffest
period in the system is the plate's own first bending mode — a few kHz — and the
workload ceiling is a guard, not a cost of doing business. Convergence of body
work is distinguished from the plate coming to rest: free recoil can retain
kinetic energy after contact has ended.

## Projectile-contact research solver

The sections below describe the earlier, explicitly authored reference solver.
Its incomplete product/contact profiles do not define the active transfer path's
construction database or decide whether an existing armor item has geometry.

### Physical contract

All mechanical quantities use SI units. Rear-face displacement, permanent
deformation, body compression and the impression in test clay are separate
outputs, not interchangeable names for one depth.

The normal force applied by the projectile must result from a contact law or a
measured, applicable force history. Projectile energy alone does not determine
the force history. In particular, neither the ballistic limit nor the inferred
depth of a crater determines rear-face deflection.

The target mechanical system is

```
M q'' + C q' + f_internal(q, state) + f_contact(q, q') = f_projectile
w_rear(x,y,t) = z(t) + theta_x(t)*y - theta_y(t)*x + w_flex(x,y,t)
```

The rigid-body and deformation components must not each receive the full
projectile energy. The same applies to successive layers. For an initially
unloaded system, the energy ledger is

```
E_in = E_out + K + U_elastic + W_plastic + W_fracture
     + W_friction_and_heat + W_body
```

The work on the body is measured at the body surface, not at the plate side of
a compressible pad. Rebound can return elastic energy; dissipative work cannot
be negative. Momentum accounting includes the body/support reactions and any
outgoing fragments.

### Implemented reduction

`BabtModel` is shared source between the server test runtime and the net471
client. It uses four translating coordinates: projectile `x_p`, local panel
mass `x_l`, remaining participating panel mass `x_r`, and body mass `x_b`.
The local and remaining masses are explicit externally resolved inputs, not
automatically the whole item's mass or a fixed fraction of it.

```
m_p*x_p'' = -F_p
m_l*x_l'' = F_p - F_contact - F_flex
m_r*x_r'' = F_flex
m_b*x_b'' = F_contact - k_b*x_b - c_b*x_b'
q = x_l - x_r
```

Projectile/panel and panel/body contact use a unilateral elastic spring with
a compression-only dashpot. If compression `s <= 0`, force is zero. Otherwise
`F = k*s + c*max(s', 0)`. The spring stores `k*s^2/2`; the dashpot dissipates
`c*max(s',0)^2`. These are declared reduced contact laws, not measured generic
properties of every bullet or pad.

For the flat simply-supported elastic plate reduction, the retained flexural
shape is `sin(pi*x/a)*sin(pi*y/b)` with its amplitude at the center. Its
generalized stiffness is

```
lambda = pi^2/a^2 + pi^2/b^2
K = D*a*b*lambda^2/4
```

This truncation does not resolve an arbitrary impact location, curved geometry,
early stress-wave propagation or edge contact. Effective masses and contact
parameters must be appropriate to that reduction. A complete numerical result
is always at most `Provisional`, including when all supplied inputs are marked
measured. It is never a claim that the full planned shell model has run.

Bonded elastic groups use an extensional-stiffness-weighted neutral axis and
the parallel-axis contribution to bending stiffness. Unbonded groups contribute
their own bending stiffness without that bonded-thickness term, but still share
the reduction's imposed deformation coordinate. Independent interlayer motion,
friction, separation and changing contact area are not resolved.

Metal yielding is an elastic-perfectly-plastic generalized spring, not a full
Johnson-Cook constitutive integration. Permanent offset is accumulated by return
mapping. The reported unloaded residual is an equilibrium estimate from those
offsets; it is not the panel displacement at the simulation's final time.

Soft fabric uses an explicitly constrained parabolic circular trial shape with
equivalent radius `R = sqrt(a*b/pi)`. With radial geometric strain from that
shape and an externally supplied package stiffness `A_s`,

```
U_membrane = 2*pi*A_s*q^4/(3*R^2)
F_membrane = 8*pi*A_s*q^3/(3*R^2)
max_trial_strain = 2*q^2/R^2
```

This is a reduced energy law, not the full membrane-wave equations above. It
does not model yarn take-up, wrinkling details or propagation of the deformation
cone. Exceeding the supplied strain domain invalidates the result. Brittle
layers are supported only within a supplied intact elastic domain; crushing,
fiber rupture, delamination and perforation are unsupported.

Contact area is an explicit input to this reduction, not an output reconstructed
from a resolved pressure field. Numerical energy/momentum errors, force, impulse,
body work and distinct body/contact displacements are diagnostic outputs. No
mechanical output is converted to HP.

The live integration labels any evaluated result `scope=REFERENCE_ONLY`. It
uses the observed incoming projectile state to evaluate a hypothetical pristine,
center-loaded flat assembly with the authored pad and normal velocity component.
It does **not** identify the actual plate-local hit location, tangential impact
conditions, local damage state, or worn carrier/pad stack. A declared `PadKey`
matches authored profiles; it does not inspect equipment worn behind the plate.
These four missing observations prevent treating the result as predicted BFD of
the actual hit. Merely completing the input JSON does not close these gaps.

The shipped projectile-contact impact profile dictionary is empty. Consequently,
this separate research entry point cannot evaluate an ordinary product without
an explicitly authored contact history/profile, even though the active transfer
path has construction and body estimates. Positive projectile-contact solver
tests use synthetic inputs only.

`IncompleteTimeHorizon` preserves the partial mechanical response with its
status. Peak values then cover only the supplied observation window, and the
unloaded residual estimate can change if further plastic flow occurs after that
window. A completed numerical integration and a settled physical event are
different conditions.

## Construction, not material labels

| Construction | Required mechanical description |
|---|---|
| Steel, titanium, aluminum plate | Density, shape, elastic stiffness, alloy-specific plasticity, support and contact |
| Bonded aramid or UHMWPE laminate | Oriented ply stiffness, transverse shear, interfaces and failure |
| Sewn or unbonded soft insert | Areal density, membrane response, yarn take-up, slip, seams and failure |
| Ceramic with backing | Brittle face, retained fragment mass, interfaces and actual backing |
| Combined | An explicit stack of identified layers |
| Transparent armor | Brittle glass layers and actual polymer interlayers/backing |

An integrated insert is not automatically soft. Conversely, the elastic modulus
of an individual fiber cannot be used as the bulk modulus of an entire sewn
package. A hard aramid shell and a soft aramid vest require different models.

Thin isotropic plate bending provides a limiting-case check:

```
D = E*h^3 / (12*(1 - nu^2))
rho*h*w'' + D*laplacian(laplacian(w)) = p_front - p_back
```

This is not a universal ballistic deflection formula. Plasticity, large
deflections, curvature, support compliance and transverse shear alter the
response. See [COMSOL's shell and plate theory](https://doc.comsol.com/6.3/doc/com.comsol.help.sme/sme_ug_theory.06.130.html).

For bonded laminates the corresponding elastic quantities are the laminate
`A`, `B`, `D` matrices, calculated by integrating each transformed ply stiffness
through its actual thickness. Delamination invalidates treating separated plies
as one bonded thickness. See [NASA RP 1351](https://ntrs.nasa.gov/archive/nasa/casi.ntrs.nasa.gov/19950009349.pdf).

For soft packages, the transverse response is driven by membrane tension and
its evolving geometry. Neither the whole package area nor an arbitrary fixed
spread diameter participates instantaneously. See [Phoenix and Porwal's
membrane impact model](https://www.sciencedirect.com/science/article/pii/S0020768303003299).

Pressure-dependent brittle damage requires a separate constitutive model and
calibration. A full JH-2 simulation is not interchangeable with reducing an
elastic modulus by remaining game durability. See [Ansys JH-2 documentation](https://ansyshelp.ansys.com/public/Views/Secured/corp/v242/en/exd_ag/ds_ex_mat_johnholm.html).

## Evidence and validation limits

Every construction must distinguish measured data, estimates and absent data.
A schema version or a positive thickness is not a validation certificate. Do
not synthesize missing contact, backing or injury parameters from armor class,
`BluntThroughput`, the ballistic limit or a desired damage number.

Mechanical verification must cover zero input, passive contacts, energy and
momentum accounting, time-step convergence, finite outputs, support conditions,
layer coupling and the limits of the chosen spatial reduction. Synthetic test
fixtures are identified as such and must not be shipped as measured products.

Empirical validation separately requires applicable impact tests: projectile
state, product construction, support/pad setup, impact location and angle,
rear-face displacement history where available, residual deformation and
penetration outcome. A clay impression alone does not calibrate body response.

Clinical injury prediction must distinguish torso, limbs and head and be
calibrated separately from armor deflection. The contact-bruise adapter above
defines a game-health conversion; it does not establish a medical conversion of
mechanical joules or millimeters to injury severity. Regional BABT
experiments measure velocity, force, impulse, deflection and injury outcomes;
see [Yoganandan et al., 2024](https://academic.oup.com/milmed/article/189/Supplement_3/659/7735961).

Claims of real-product accuracy still require product coverage with applicable
data, mechanical validation, injury calibration and live-raid validation of the
complete event path. The active implementation is an explicitly estimated
reduction whose numerical budget and runtime integration can be tested
independently of those claims.

## Release preparation verification: 2026-09-07

The 1.5.0 release package was built from the versioned working tree. Both client
and server Release builds completed with zero warnings and zero errors. Client
tests passed **653/653**. Server tests passed **467/472**; the five failures are
byte-for-byte the same assertions and values reproduced from the clean 1.4.1 tag:
the two AramidUD thickness anchors, the MildSteel and AramidUD error-shape checks,
and the M193/M80 fibre ordering check. The focused BABT server suite passed
**31/31**.

The resulting `dist/PLATE-1.5.0.zip` has SHA-256
`3AB4BC4D297E80D3CE33887418E28EEF7DD31C7C79C9296DBAE4F5635A55E5F9`.
Packaging and build verification do not establish Unity hook attachment, marker
appearance or the new injury path in a live raid. No deployment or new live-raid
acceptance was performed during release preparation.

## Active transfer verification: 2026-09-05

The final Release solution build succeeded. Client tests passed **647/647**;
server tests passed **467/472**, with the same five pre-existing penetration-model
failures listed below. No package, game deployment or live-raid test was performed.
Test reports are in the respective test projects' `bin/TestResults` directories.

The client count includes an explicit host limitation. The desktop .NET Framework
host rejects the game's `DeltaTimeDelegate` metadata while preparing each of
`Player.ApplyShot`, `Player.ProceedDamageThroughArmor` and `Player.ApplyDamageInfo`,
before Harmony compiles a PLATE hook. The fixture probes each unpatched original
independently and still attempts the full production patch set. It accepts only
the corresponding exact, evidenced host failure; other patch failures remain
failures. Original and patch parameter contracts are checked separately. These
checks do **not** confirm attachment or health delivery in Unity/Mono. The existing
three `ActiveHealthController.ApplyDamage` hooks also retain their previously
documented desktop-host limitation.

Transferred-response tests cover stop and pierce, the aggregate energy/impulse
budget, embedded and outgoing mass, uncertain secondary fate, material/thickness
scaling, zero load, repeated and pooled shots, and delivery ownership. Production
resolver scenarios include steel, UHMWPE, soft aramid and ceramic/backing on the
thorax and abdomen. Prescribed projectile outcomes in these scenarios are test
inputs, not new claims about an armor product's ability to stop that projectile.

Actual time-step halving produced the following convergence check:

| Scenario | Coarse / fine step | Coarse / fine net body work |
|---|---|---|
| 8 g at 300 m/s, stopped by 6.35 mm steel | 10.729 / 5.364 microseconds | 0.898147 / 0.898520 J |
| 48 g at 780 m/s, stopped by ceramic/backing, thorax | 3.016 / 1.508 microseconds | 228.684 / 228.580 J |

Both work differences were below 0.05%. The ceramic runs each retained one
brittle dropout and approximately 39.7118 J in the fracture reservoir. A separate
100-hit mixed steel/ceramic smoke run used 1,045,750 integration steps and about
74 ms on the test host; this is not an in-raid frame-time measurement.

The 0.898 J steel scenario maps to about 0.13 HP on the existing 7 J/HP contact
scale. Removing the old floor/cap therefore does not imply every rifle hit must
exceed 2 HP or every .50 hit must exceed 40 HP: the result follows estimated work
on the body, with experimental calibration still outstanding.

Full mechanical response remains unavailable for unknown stacks and curved
regional geometry; those hits deliver zero blunt injury with a counted reason.
A missing exact shot ledger retains the established game armor result. In addition, the late
health-call update does not rewrite the outer `ApplyShot` value copy used by
vanilla reaction/notification code; health receives the combined damage and the
PLATE overlay has its own wound/BABT breakdown. These event paths require raid
validation.

## Earlier diagnostic verification: 2026-09-05

The pre-change baseline was 587 passing client tests and 435 passing server
tests with 5 server failures. After implementation and review, Release client
tests passed 606/606; Release server tests passed 455/460 with the same 5
baseline failures. Solution Release build succeeded. No game deployment or
live-raid validation was performed.

The unchanged server failures are the two AramidUD thickness anchors at 5.7 and
6.8 mm, the MildSteel and AramidUD thickness-error-shape checks in
`BallisticLadderTests`, and the M193/M80 ordering check in `NijPenetrationTests`.
These results do not certify the existing penetration model.

Review corrected the distinction between contact and body compression, stale
pooled-shot/delivery state, exact blocker matching, same-item component grouping,
nonfinite/unknown schema inputs and diagnostic exception isolation. Independent
mechanical checks verified elastic velocity/work scaling, zero body work before
contact, incomplete observation-window status, and refusal outside constitutive
domains. The four live applicability gaps described above remain unresolved and
are explicitly marked in reference-scenario output.

That earlier revision was a diagnostic/research prototype with legacy gameplay
damage, including the 2/40 HP plateaus. The active resolved-transfer path and
its subsequent verification are separate from that historical test count.
