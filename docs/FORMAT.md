# The .oplane file format (version 1)

An `.oplane` file is a zip archive holding one plane. Any tool may read or write it; this page is the contract.

| Entry | Required | What |
|---|---|---|
| `aircraft.json` | yes | The design (below). |
| `meshes.json` | no | Fuselage meshes, a JSON array of `{ name, vertices, triangles, triangle_materials }`. |
| `report.json` | no | What changed when the plane was converted (`{ items: [{ level, message }] }`). |
| `thumb.png` | no | A preview picture. |
| `builder.json` | no | The OpenPlane app's editable version of the plane (`"format": "openplane-builder/2"`, see [builder.json](#builderjson)), so it reopens in the builder exactly as it was made. It records a hash of `aircraft.json`; if another tool changes `aircraft.json`, the app ignores `builder.json` and rebuilds its editable version from the design. The game mod never reads it. |
| `references/<sha1>.png` (or `.jpg`, `.webp`) | no | Blueprint pictures the builder shows behind the plane, listed in `builder.json`. Builder-only; the app leaves them out when sharing unless asked to keep them. |
| `layers/<sha1>.png` | no | The pictures of the paint's layers (`paint_layers` in `builder.json`), up to 4 MB each. Builder-only; kept when sharing. |
| `models/<sha1>.glb` (or `.gltf`, `.obj`, `.stl`, `.fbx`, `.zip`) | no | The model files parts came from (`model_ref` in `builder.json`), whole, so their full detail can be fetched again. Up to 128 MB each. Builder-only; left out when sharing. |

All JSON uses `snake_case` keys. Units are metres, degrees, newtons, kilograms and seconds. Axes follow Unity:
x right, y up, z forward. Points are `[x, y, z]` arrays in the plane's own space; rotations are `[x, y, z, w]` quaternions.

## aircraft.json

```jsonc
{
  "format": "openplane/1",           // required; readers accept "openplane/1" and "openplane/1.x" and reject the rest
  "id": "3f9c0a7e5b1d2468",           // optional: the plane's stable id (see "Identity" below)
  "name": "Kestrel Mk2",
  "author": "Meta",
  "description": "optional text",
  "origin": {                         // optional: where it came from; keep the original builder's credit
    "source": "flyout",               // "flyout" or "openplane"
    "craft_name": "Kestrel", "builder": "someone", "source_version": "0.2504", "converted_with": "OpenPlane 0.1.0",
    "variant_of": null, "family": null, "variant_label": null   // a variant: the first plane's id, the family's name, and its own label ("B")
  },
  "donor": "Multirole1",              // stock Nuclear Option plane whose cockpit, systems and weapons are reused
  "wings": [{
    "name": "Wing 12", "root_leading": [..], "root_trailing": [..], "tip_leading": [..], "tip_trailing": [..],
    "up": [0, 1, 0],                  // lift direction (unit vector)
    "root_twist_deg": 0, "tip_twist_deg": 0,   // informational: the corners already include any twist
    "thickness_ratio": 0.1, "fuel_tank": false,
    "holds_g": 13.5,                  // optional: the wing breaks off above this many g; absent = no pull breaks it
    "whole_chord_m": 3.2,             // optional: only on a stretch between two points of a wing, the mean chord of that whole wing (m); its lift sits a quarter of it ahead of the stretch's middle
    "thickness_raw": null,            // converted planes: Flyout's own four thickness numbers (unit not confirmed; not used)
    "swing": null,                    // optional: a swing wing, as in builder.json
    "material": 2,                    // optional: palette index; absent = the plane's paint (surfaces too)
    "section": { "camber": 0.02, "camber_at": 0.4, "reflex": 0, "sharp": false, "tip_thickness": 0.08, "tip_camber": 0.01 },   // optional: absent = plain symmetric; the tip's own thickness and camber
    "paint": { "top": [..], "under": [..] },   // optional, surfaces too: its place on "paint_sheet": [root across, front up, tip across, back up], 0 to 1
    "surfaces": [{
      "role": "aileron",              // aileron, elevator, rudder, flap, elevon, ruddervator, flaperon, airbrake, slat, fixed, other
      "edge": "trailing",             // or "leading"
      "root_leading": [..], "root_trailing": [..], "tip_leading": [..], "tip_trailing": [..],
      "min_deg": -20, "max_deg": 20, "servo_deg_per_sec": 90,
      "inputs": [{ "axis": "roll", "gain": 20 }]   // pitch, roll, yaw, flaps, brake, throttle, gear
    }],
    "inputs": [{ "axis": "pitch", "gain": 20 }],  // optional: the whole panel turns (all-moving tail, stabilator, turning fin)
    "min_deg": -20, "max_deg": 20,     // its travel; these are left out for a fixed panel
    "servo_deg_per_sec": 60            // optional: how fast it turns (0 or absent: the stock plane's speed)
  }],
  "fuselages": [{ "name": "Fuselage 1", "mesh_index": 0, "bounds_min": [..], "bounds_max": [..],
                  "frontal_area": 1.2, "wetted_area": 30.5, "skin_thickness": 0.006 }],
  "engines": [{ "type": "turbofan", "title": "KRT-100", "position": [..], "thrust_direction": [0, 0, 1],
                "diameter_m": 1.08, "max_thrust_n": 63000, "afterburner_thrust_n": 97700,
                "power_kw": null, "prop_diameter_m": null, "estimated": true,
                "vectoring_deg": 15, "vectoring_yaw": false,   // optional: a nozzle that turns with the stick (and rudder)
                "hover": true }],         // optional: a jump jet's engine (nozzles in "hover_nozzles") or a propeller that tilts
  "gear": [{ "position": [..], "strut_length": 0.36, "travel": 0.17, "wheel_radius": 0.2, "leg_in_m": 0.7, "wheels": 4,   // both optional. leg_in_m: how much nearer to the middle the leg's top is than its wheel; wheels: 1, 2, 4 or 6 on the leg (in the game the legs are the stock plane's)
             "steerable": true, "brakes": true, "retractable": true }],
  "hardpoints": [{ "position": [..], "rotation": [0, 0, 0, 1], "original_payload": "missile",
                   "allows": ["missile-ir", "missile-radar", "missile-ground", "bomb", "rockets"], "internal": false,
                   "carries": "mun-1a2b3c" }],   // optional: the plane's own weapon (an id in "munitions") it is loaded with
  "tanks": [{ "position": [0, 0.1, 1.5], "kg": 1800 }],   // optional: fuel tanks placed by hand (fuel in each when full); absent = the fuel is in the wings
  "munitions": [{                     // optional: up to 8 missiles and bombs of the plane's own
    "id": "mun-1a2b3c", "name": "Lance", "kind": "radar",   // ir, radar, antiradar, ground, cruise, glide, bomb: which seeker it gets
    "length_m": 3.7, "diameter_m": 0.18, "nose": "ogive", "nose_length": 2.6,   // ogive, cone, dome or flat; nose_length in diameters
    "fin_span_m": 0.6, "fin_chord_m": 0.3, "fin_sweep_deg": 35, "canard_span_m": 0, "canard_chord_m": 0.1,
    "wing_span_m": 0, "wing_chord_m": 0.2, "warhead_kg": 20, "piercing": false,
    "fuel_kg": 50, "burn_s": 4, "sustain_share": 0.4, "sustain_s": 8,   // the second, longer burn's share of the fuel
    "g_limit": 35, "color": [0.8, 0.8, 0.8], "bands": true }],
  "guns": [{ "position": [..], "direction": [0, 0, 1], "caliber_mm": 27, "rounds_per_minute": 1730,
             "muzzle_velocity": 1115, "barrels": 1,
             "hide_barrel": false,        // optional: true hides the gun's barrel in the game (it still fires)
             "turret": null }],           // optional: one of the game's own turrets here instead of a fixed gun
  "loadout": { "never": ["missile-ir", "nuclear"] },   // optional: weapon kinds kept off every station
  "cockpit": { "position": [..],
               "eye": [..],                 // optional: the pilot's eye; default 0.7 m above position
               "own_view": true,             // optional: fly from this cockpit in the game (default true)
               "hud": "none", "hmd": false,  // optional: hide the game's head-up display ("game" keeps it) or its helmet display
               "open": true,                 // optional: the skin round the seat is cut away and a tub built in
               "stock": {                    // optional: a stock plane's cockpit brought in by the mod, from the player's own game
                 "plane": "Fighter1",        // which one
                 "scale": 1, "shift": [0, 0, 0],   // optional: its size (0.5 to 1.6, about the eye) and metres right, up, ahead
                 "interior": true, "dials": true },   // optional: false leaves out its panel, seat and stick, or its head-up dials
               "canopy": { "ahead_m": 1.12, "behind_m": 1.4, "width_m": 0.76, "above_m": 0.24, "bows": 2, "frame_m": 0.055, "bow_m": 0.03, "tail_m": 0.6 },
               "rear_seat": { "behind_m": 1.4, "up_m": 0.2 } },   // optional: a second seat behind the first (1.35 to 2.4 m behind the eye, 0 to 0.5 m higher), with its own panel from the kits; a canopy over two seats can have 3 bows
                                            // canopy, optional: the size of a
                                            // fitted canopy, measured from the eye; bows: 0 to 2; frame_m: a broad frame, absent for slim tubes; bow_m: its bows' width, absent: 0.55 of frame_m; `mirror_m`: its middle mirror's width, 0 for none, absent: 0.16; tail_m: a painted fairing this long behind the glass, going on from it at the same width, height and slope and lying down on a back that stands up behind the seat, absent: glass to the end (the game reads only the finished shapes)
  "sensors": { "radar": true, "irst": false, "targeting_pod": false, "radar_warning": true, "countermeasures": true, "jammer": false,
               "own": true,                  // optional: use these; absent or false = the stock plane's sensors
               "radar_range_km": 50, "radar_angle_deg": 60, "flares": 60 },   // optional
  "bay_doors": { "ends": "saw", "deep_m": 0.15, "teeth": 4, "color": [0.3, 0.33, 0.31] },   // optional: how the weapon bays' doors end front and back (straight, pointed or saw; teeth over the width of both doors) and the colour inside
  "stealth": { "coating": "partial", "hidden_intakes": true, "shielded_exhaust": false },   // optional; coating: partial or full
  "protection": { "armor": "light", "self_sealing": true, "cockpit": "heavy", "engines": "medium", "wings": "none" },   // optional; armor: none, light, medium or heavy; cockpit, engines and wings: plate of their own, absent = as armor
  "game": { "price_m": 80, "rank": 3 },    // optional: price in millions and rank 0 to 6; absent = worked out from the plane
  "handling": { "g_limit": 9, "aoa_limit_deg": 25,   // 0 means "use the donor's value"
                "roll_rate_dps": 240,        // optional: the fastest roll, degrees a second (20 to 720); absent = what suits its g limit
                "pitch_answer": 1.3, "roll_answer": 1.2, "yaw_answer": 1,   // optional: how quickly it answers the stick, 1 = as usual (0.4 to 2.5)
                "stick_smoothing_s": 0.1,    // optional: spreads the stick's movements over this long (0 to 1)
                "computer": 1,               // optional: the flight computer's share in moving the nose, 1 = it flies, 0 = the stick moves the surfaces
                "flyout_gain": null, "flyout_rate_damp": null },   // converted planes: Flyout's own numbers, not used
  "mass": { "empty_kg": 0, "fuel_kg": 0, "center_of_mass": null },   // 0/null means "estimate it"
  "paint": { "base_color": [0.6, 0.62, 0.64, 1], "metallic": 0, "smoothness": 0.3,
             "stock_livery": false,        // optional: true = the stock plane's livery in the game instead of these colours
             "skin": "panels",             // optional: "smooth", "panels" (default), "riveted" or "stealth": detail drawn over the paint
             "wear": 1 },                  // optional: 0 factory new, 1 in service (default), 2 worn
  "paint_sheet": "<sha1>.png",        // optional: one picture with everything painted on the bodies, kept with the decals' pictures
  "paint_relief": "<sha1>.png",       // optional, laid like paint_sheet: red and green are the skin's bumps (a normal map's x and y, green up), blue its
                                      // shine (128 the paint's own, up to 255 bare metal, down to 0 dull with soot and dirt)
  "materials": [{                     // optional palette; meshes, panels and surfaces point at it by index
    "id": "m0", "name": "Paint", "kind": "paint",   // "paint", "glass" (see-through: alpha is opacity) or "light" (glows)
    "color": [0.7, 0.7, 0.7, 1], "metallic": 1, "smoothness": 0.15, "finish": null,      // finish: an original textured finish, drawn as colour
    "skin": null,                       // optional: this paint's own skin detail; left out = the plane's
    "picture": "<sha1>.png",            // optional: colours, times "color" (see "Pictures on materials" below)
    "normal_picture": null, "metal_picture": null, "glow_picture": null }],   // optional: bumps; metal and roughness; what glows
  "instruments": [{                   // optional: cockpit instruments OpenPlane draws and animates
    "name": "Speed", "kind": "gauge", // gauge, attitude, compass, screen, hud, mirror, lever
    "reads": "airspeed",               // gauges: airspeed (km/h), altitude (m), radar-altitude, vertical-speed (m/s), rpm (%), throttle, fuel (0-1), g, aoa (deg), heading, clock;
                                       // screens: the live page they show (flight, engine, nav, tactical, camera, fuel, weapons, threat or own; absent: a plain display);
                                       // levers: what moves them (throttle, gear or stick) or what they switch (engine, radar, lights, assist, guns; the pilot works those and the gear lever); absent: they stay still
    "aspect": 1,                       // optional: a screen's height for a width of 1 (0.2 to 2); left out, 0.75
    "pages": ["flight", "engine"],     // optional: a screen's pages, changed in the game with the screen-page key; the kits leave out pages the plane's own "sensors" have nothing for
    "readouts": [{                     // optional: what the page "own" of a screen, or the glass of a hud, shows (at most 24)
      "reads": "airspeed-kt",          // airspeed, airspeed-kt, mach, altitude, altitude-ft, radar-altitude, radar-altitude-ft, vertical-speed, heading, g, aoa,
                                       // throttle, rpm, fuel, missiles, weapon, ammo, gear, warning, clock; on a hud also sight, path and horizon
      "x": -0.7, "y": 0,               // its middle, from -1 (left, bottom as the pilot sees it) to 1; sight, path and horizon place themselves
      "size": 0.11,                    // how high the letters are, as a share of the screen's height
      "bar": false, "bare": false }],  // bar: fills up (throttle, rpm, fuel); bare: without its name
    "position": [..], "rotation": [x, y, z, w],   // the face looks along rotation applied to +y; 12 o'clock is rotation applied to +z
    "size": 0.08, "min": 0, "max": 800, "min_deg": 30, "max_deg": 330 }],   // needle angles clockwise from 12 o'clock
  "lights": [{ "name": "Left wingtip", "kind": "nav",   // nav, strobe, beacon (blinking), landing, strip
               "position": [..], "rotation": [0, 0, 0, 1], "color": [1, 0, 0, 1], "size": 0.12 }],
  "stats": { ... }                    // derived numbers written for convenience; never authoritative
}
```

Engine `type` is one of `turbofan`, `turbojet`, `ramjet` (its thrust is the most it gives, near Mach 2.5; none standing
still), `piston-prop`, `turboprop`, `electric-prop`, `rotor`, `unknown`.

- **Twist.** A panel's four corners are its real shape: any twist is already in them. `root_twist_deg` and
  `tip_twist_deg` are informational and nothing applies them again. OpenPlane's builder writes the twist it built into
  the corners; converted planes keep Flyout's own twist numbers there, which Flyout stores apart from the corners (its
  unit isn't confirmed), so converted wings are untwisted.
- **Tilting propellers.** `"hover": true` on a propeller engine tilts it straight up to hover and forward to fly; its
  `tilt_pivot` is the point it turns about. A panel with `tilt_pivot` tilts with it, and so does a mesh whose motion has
  the driver `tilt`. The pivots are set when the plane is saved. The mod builds such planes on the game's tilt-wing.
- **Jump jets.** `hover_nozzles` lists the nozzles that swing down: `{ "position", "radius_m", "share", "front",
  "mesh_index" }`. `share` is its part of the hovering engines' thrust (all together 1) and `front` marks the pair ahead of
  the balance point.
- **Folding wings.** A panel with `fold_deg` (10 to 170) is the outer part of a folding wing: its root chord is the hinge
  and it turns up by that many degrees when the plane is parked with its engines off (from 0.2.4, on the plane's own
  airframe; otherwise it stays spread). It lies spread in the file.
- **Stats** are recomputed by every reader from the shape; a file's `stats` are never used.
- **In the OpenPlane 0.1 mod**, a plane is lined up with its stock plane by centre of gravity. The stock plane's
  landing-gear legs move under the `gear` wheels (across, and the nose leg also along the plane) and steer and brake as
  `steerable` and `brakes` say; wheel size, strut length and retraction stay the stock plane's. From 0.8.1 a wheel with no stock leg left gets one made
  like its neighbour's (up to 12 more). The stock weapon
  stations move onto the `hardpoints` (stations with no hardpoint aren't offered) and, from 0.2, offer only the kinds
  each hardpoint `allows` (a left and right pair offers what both allow, a bay what any bay hardpoint allows) and none
  of `loadout.never` (the station kinds plus `nuclear`; drop tanks and gun pods stay where a list doesn't name them).
  The stock guns fire from `guns` positions at their `rounds_per_minute` and, from 0.2, become the game's gun nearest
  `caliber_mm` (with the same weight of ammunition). The stock control surfaces take the travel (`min_deg`, `max_deg`, input
  `gain`s) and `servo_deg_per_sec` of the design's surfaces and all-moving panels riding on them, within 0.4 to 2 times
  the stock travel; `handling.g_limit` and `handling.aoa_limit_deg` set the fly-by-wire's limits; engines give
  `max_thrust_n` dry and `afterburner_thrust_n` with afterburner. The cockpit eye sets the game's cockpit view (unless
  `own_view` is false), and the plane's colours, glass, interior, instruments and lights are drawn (unless
  `paint.stock_livery` is true, or the file has no `materials` and the base colour of a new design).
- Files without `materials`, `instruments`, `lights`, `eye` or `stock_livery` are read exactly as before: those
  fields are left out of a file when unused.
- **Helicopters**: `rotors` lists
  each rotor as `{ "role": "main" | "tail" | "fan" | "notar", "title", "position" (hub), "axis" (unit vector it
  pushes along: up for a main rotor, sideways for a tail), "radius_m", "blades", "chord_m", "rpm", "direction": "ccw" |
  "cw" (seen looking against the axis), "collective_min_deg", "collective_max_deg", "cyclic_deg" }`. A design with a
  main rotor is a helicopter; its `donor` is a stock helicopter (`AttackHelo1`, the SAH-46 Chicane, for one main
  rotor; `UtilityHelo1`, the UH-90 Ibis, for two to eight, each of which lifts where it stands). In the game a main rotor has 2 to 8 blades. Engines of type `turboshaft` give `power_kw` to the rotors and no thrust. A gear leg with
  `"skid": true` is a skid tube (`skid_length_m` long, `wheel_radius` its tube radius). Planes' files never contain
  these fields.
  A rotor may have a `look`, which changes nothing about how it flies: `{ "head": "auto" | "hinged" | "plates" | "seesaw" | "cap", "fairing": "auto" |
  "none", "root_cut_pct" (where the blades begin, % of the radius), "tip_chord_pct", "tip": "swept" | "square" | "rounded" | "wide", "droop_deg" (how far
  the resting blades hang), "start_deg" (the blades turned at rest; two rotors whose discs overlap turn opposite ways at one speed, one of them half
  a blade's gap further round), "blade_color", "tip_color" ([r, g, b], 0 to 1) }`. Without one it gets the head and blades that fit it.

## Identity

`id` names the plane: tools make a new one when a plane is created (a new plane, a conversion, a copy) and keep it when
the plane is edited, renamed, shared or imported. The game mod calls a plane `op.<id>` (lower case; letters, digits,
`-` and `_`; at most 48 characters). A file without an `id` is called `op.h<16 hex digits>`, from the SHA-256 of its
unzipped `aircraft.json` and `meshes.json` (each preceded by its length as 8 bytes, little-endian), so the same file
gets the same name on every computer, however it was zipped. Two files with the same id are the same plane: the mod
loads the first (by file name) and logs a warning.

## Checks and limits

Readers refuse a file (with a message saying why) when:

- a number isn't finite (`NaN`, `Infinity`), a point hasn't exactly 3 numbers or a rotation exactly 4;
- a fuselage's `mesh_index` points past `meshes.json`, a mesh's `vertices` or `triangles` length isn't a multiple of 3,
  or a triangle points at a corner that doesn't exist;
- the zip has more than 512 entries, or an entry is bigger than its limit: `aircraft.json` 32 MB, `meshes.json`
  128 MB, `builder.json` 64 MB, `report.json` and `thumb.png` 8 MB, each reference picture 64 MB (at most 32 of them,
  256 MB in all; extra or larger pictures are left out). Sizes are checked while unpacking, not only as the zip
  declares them;
- the plane has more than 2,000,000 triangles or 2,000,000 corners in all.

A `triangle_materials` list of the wrong length is read as all skin. The builder keeps planes it saves within these
limits (a shape is smoothed less if smoothing would take it over 500,000 triangles).

## Meshes

`vertices` is a flat array `x, y, z, x, y, z, ...` in plane space. `triangles` holds three vertex indices per triangle,
wound so normals point outwards. OpenPlane writes each corner once (same place, same spot on the paint sheet) and to a tenth of a
millimetre, the cockpit's parts to a hundredth; a file with separate corners reads just the same. `triangle_materials` has one material slot per triangle, and the optional `materials`
list maps each slot to a palette index (`-1` or out of range is the plane's paint). Without that list (older files),
slot 0 is the paint and any other slot is glass. `role` is `"interior"` for cockpit interior pieces (seats, consoles):
the game shows them from the cockpit and the flight estimates leave them out of drag and weight. The role `"hover"` is a
jump jet's nozzle, which swings down. The role `"cover"` is the look of a working part, named in `covers`: `{ "wing": 0 }` for a
wing panel, `{ "wing": 0, "surface": 1 }` for a control surface of it (both count from 0 in `wings`), `{ "gear": 0 }` for a landing
gear leg. The game draws it in that part's place and turns it with it. It has no weight or drag of its own, as the part has them.

## Pictures on materials

A material can have pictures of its own, as models from other programs do. They are PNG or JPEG files kept with the
decals' pictures (`decals/<sha1>.png`), up to 4 MB and 2048 pixels a side each, 64 for all the materials together.

- `picture`: colours (sRGB), multiplied by `color`.
- `normal_picture`: bumps, the OpenGL kind (green is up).
- `metal_picture`: as in glTF, blue is how metallic (times `metallic`) and green how rough (times 1 - `smoothness`).
- `glow_picture`: the light it gives off.

A mesh says where it lies on them with `picture_uvs`: `u, v, u, v, ...`, one pair for each vertex, from the picture's
bottom left; past 0 to 1 the picture repeats. A list of the wrong length, or with numbers over 10,000, is dropped. On a
part without it the pictures repeat every 2 m.

Two optional fields a mesh leaves out when it doesn't need them:

- `uvs`: where each vertex lies on the plane's `paint_sheet`, two numbers each from 0 to 1, up from the bottom left; below
  0 where nothing is painted.
- `motion`: how it moves in flight: `{ "driver", "slide", "pivot", "axis", "amount", "from", "to", "seconds",
  "parent_mesh" }`. `driver` is `gear`, `airbrake`, `canopy`, `bay`, `throttle`, `speed`, `pitch`, `roll`, `yaw`, `spin`,
  `tilt` or `none`. It turns `amount` degrees about `axis` through `pivot` (or slides that many metres along it) as its driver goes
  from `from` to `to`, and rides on `parent_mesh` when that is set. With `reverse` the mesh is drawn at the far end of its way, like a
  gear leg with its wheels down: as drawn with the driver at 1, moved with it at 0.

## builder.json

The builder's own description of the plane: the parts a player edits. `aircraft.json` and `meshes.json` are always
made from it by OpenPlane.Core (`DesignGenerator`), so other tools only need `aircraft.json`.

```jsonc
{
  "format": "openplane-builder/2",
  "id": "3f9c0a7e5b1d2468",           // the same id as aircraft.json (the app keeps them equal)
  "name": "Kestrel", "author": "Meta", "description": null, "origin": null, "donor": "auto",
  "fuselages": [{                     // "loft": rings; "mesh": a fixed shape kept from a converted plane (meshes.json)
    "id": "fus1", "name": "Fuselage", "kind": "loft", "position": [0, 0, 0], "mirror": false, "sides": 24,
    "rotation_deg": [0, 0, 0],        // Euler degrees in Unity's order: about z, then x, then y (q = qy * qx * qz)
    "smooth": 0,                      // 0-3: rings added along the body on a curve (2^level - 1 in every gap)
    "fair": true,                     // the curve goes by the distances between the rings and never swells past them (0.6); left out: Catmull-Rom
    "rings": [{ "z": 4.2, "y": 0, "width": 0.8, "height": 0.8, "roundness": 1,
                "points": null,       // optional cross-section: [dx, dy, dz] per point from (0, y, z), top first, then towards +x
                "shoulders": null }], // optional, builder only: the numbers a "blended shoulders" section was made from: "body" (its share
                                      // of the width), "edge" (its height, -1 bottom to 1 top), "thick" (share of the height)
                                      // "sharp": true on a ring: the smoothing stops there, an edge you can see (0.6)
                                      // "edge": { "kind": "pointed" or "saw", "deep": 0.4, "teeth": 3 } on the last ring: how the builder
                                      // cut the tail end; the points hold it already (0.8)
    "open_nose": 0, "open_tail": 0,   // how deep (m) the nose or tail is hollow, for an intake or nozzle you can see into; left out at 0
    "tilts": true,                    // optional: tilts up with the propellers (a tilting engine's nacelle)
    "motion": null,                   // optional, mesh kind: how it moves (see "Moving parts" below)
    "material_id": "m1", "interior": false,   // optional: palette entry; a cockpit interior piece
    "paint_area": { "right": [0, 0, 0.2, 0.1], "left": null },   // optional, wings and shapes too: its place on "paint_sheet" once painted
    "mesh_index": 0, "scale": 1,      // mesh kind: index into meshes.json; scaled and turned about the mesh's bounds centre
    "source_frontal_area": 1.2, "skin_thickness": 0.006, "source_part_id": null   // kept from a conversion
  }],
  "shapes": [{                        // free-form body parts: canopies, intakes, pods, spines, fairings
    "id": "shape-ab12cd", "name": "Canopy", "position": [0, 0.8, 2], "rotation_deg": [0, 0, 0], "scale": [1, 1, 1],
    "mirror": false, "material": "glass", "subdivision": 1,           // Catmull-Clark levels 0-3, applied when saved too
    "material_id": "m1", "interior": false,                           // optional: palette entry (wins over "material"); interior piece
    "motion": null,                                                   // optional: how it moves (see "Moving parts" below)
    "vertices": [[0.1, 0.2, 0.3], ...], "faces": [[0, 1, 2, 3], ...], // polygons, wound so cross(b - a, c - a) points outwards
    "source": "capsule",              // box, cylinder, sphere, cone, capsule, obj, mesh or model
    "recipe": null,                   // optional: how the corners and faces were made (see "Recipes" below)
    "material_ids": ["m1", null], "face_materials": [0, 0, 1],        // optional: a material for each face (null: the plane's paint); "material_id" wins. Where some faces are null, "paint_sheet" lies on those only
    "face_uvs": [[0, 0, 1, 0, 1, 1, 0, 1], null],                     // optional: per face, where its corners lie on the material's pictures
    "model_ref": { "file": "<sha1>.glb", "node": 3,                   // optional: the model file it came from (models/) and the part in it
                   "units": "auto", "up": "y", "forward": "+z",       //   and how that file was read
                   "name": "jet.glb", "scale": 1, "middle": null,     //   optional: its own name, metres to a unit, the point of the model that is the plane's middle,
                   "fix": ["holes"], "nodes": null, "limit": 5000,    //   the faults mended, the parts that came in as this one, the most triangles it was given,
                   "at": [0, 1, 2], "print": "3f2a..." }              //   and where and as what it came in, so Refresh can tell the player's changes from the file's
    "covers": { "part": "wing-1", "surface": "s1" }                   // optional: it is the look of this wing or landing gear leg ("surface": of that control surface)
  }],
  "wings": [{ "id": "wing-1", "kind": "wing", "root": [0.5, 0, 1], "span": 4, "root_chord": 2, "tip_chord": 1, "sweep_deg": 10,
              "dihedral_deg": 3, "incidence_deg": 1, "twist_deg": 0, "vertical": false, "mirror": true, "thickness_ratio": 0.12, "holds_g": 13.5,
              "section": null,        // optional: as in aircraft.json
              "stations": [{ "at_pct": 40, "chord": 1.8, "back": 0.2, "rise": 0, "twist_deg": -1, "thickness_ratio": 0.1, "camber": 0.02 }],   // optional: points along the wing, see "Points along a wing" below
              "curved": false,        // optional: the edges run through the points as a curve instead of straight
              "swing": { "pivot": [1.6, 0, -1], "swept_deg": 35, "mode": "auto", "forward_mach": 0.6, "swept_mach": 0.9 },   // optional: a swing wing; mode "auto" (by speed) or "manual"
              "fold": { "at": 0.6, "angle_deg": 120 },   // optional: folds up when parked, from this share of the span
              "tilt_from": 0,         // optional: tilts with the propellers from this share of the span outwards
              "moving": { "type": "ruddervator", "min_deg": -25, "max_deg": 25, "inputs": null },   // optional: the whole panel turns, like a surface of this type
              "surfaces": [{ "id": "s1",      // only one with a model of its own has an id
                             "type": "aileron", "edge": "trailing", "from_pct": 58, "to_pct": 95, "chord_pct": 25,
                             "min_deg": null, "max_deg": null, "servo_deg_per_sec": null,
                             "inputs": null }] }],   // null = the type's defaults; input gains are for the +x side
              // "kind": "panels" (a converted wing): "panels" as in aircraft.json, moved by "offset" and sized by "scale"
  "engines": [{ "type": "jet",        // jet, prop or shaft (turns a helicopter's rotors)
                "variant": null, "source_type": null, "sizing": "thrust", "thrust_kn": 45, "afterburner_kn": 0,
                "diameter_m": 0.9, "turbine_temp_k": 1400, "afterburner": false, "power_kw": 600, "prop_diameter_m": 2.4 }],
  "rotors": [{ "role": "main", "tilt_deg": 0, "push_left": false, "radius_m": 7, "blades": 4, "chord_m": 0.5, "rpm": 290 }],   // helicopters only
  "gear": [{ "kind": "main" }],       // nose, main, tail, skid or other; the rest as in aircraft.json
  "decals": [{ "image": "<sha1>.png", "position": [..], "normal": [1, 0, 0], "rotation_deg": 0, "width_m": 1, "height_m": 1,
               "depth_m": 0.5, "opacity": 1, "mirror": false, "read_same": true, "flip_x": false }],   // read_same: the mirrored copy's text isn't back to front
  "openings": [{ "id": "opening-ab12cd", "name": "Cabin windows", "kind": "window",   // window (a dark pane), glass (see through) or hole; cut out of the bodies' meshes, so aircraft.json has nothing about them
                 "position": [1.2, 0.3, 4], "normal": [1, 0, 0], "rotation_deg": 0, "width_m": 0.26, "height_m": 0.36,
                 "point_m": 0,   // optional: its top and bottom run out to a point, so deep and within the height (wheel doors of a stealth jet)
                 "corners": 0.7, "taper": 0, "lean": 0,   // 0 square to 1 round; narrower at the top (to 0.7) or the bottom (to -0.7); the top to one side (-1 to 1)
                 "frame_m": 0.025, "depth_m": 0,          // the raised rim's width; a hole's depth, or how far behind glass a dark wall is (0: none)
                 "count": 12, "spacing_m": 0.52,          // optional: a row running back along the skin
                 "ribs": true,                            // optional: a hole's floor and walls carry ribs, as a wheel well's do
                 "doors": 2,                              // optional: 1 or 2 doors cut from the skin over a hole; they open with the landing gear. In aircraft.json they are meshes with a motion
                 "mirror": true, "material_id": null, "frame_material_id": null }],
  "hardpoints": [], "guns": [], "cockpit": { "position": [0, 0.7, 3] },
  "sensors": {}, "stealth": {}, "bay_doors": {}, "protection": {}, "game": {}, "munitions": [], "handling": {}, "mass": {}, "paint": {},   // as in aircraft.json
  "paint_relief": "<sha1>.png",        // as in aircraft.json
  "tanks": [{ "id": "tank1", "name": "Front tank", "position": [0, 0.1, 1.5], "mirror": false, "kg": 1800, "form": "long" }],   // optional; form: block, long or flat, only how it is drawn
  "paint_layers": [{                   // optional: what paint_sheet and paint_relief were put together from, the lowest first (up to 10)
    "id": "base", "name": "Paint",
    "kind": "paint",                   // "paint" covers what is under it, "shade" makes it darker or lighter (200 = as it is), "lines" shades with its red and cuts as deep as its blue
    "made": null,                      // optional: one of the app's own drawings: "lines", "wear", "chips" or "letters"
    "finish": null,                    // optional: "metal" = shines like bare metal
    "opacity": 1, "hidden": false,
    "picture": "<sha1>.png" }],        // layers/<sha1>.png, laid like paint_sheet; left out while nothing is on it
  "references": [{ "id": "ref1", "name": "Side view", "image": "<sha1>.png", "view": "side",   // top, side or front
                   "center": [0, 0], "width_m": 14, "rotation_deg": 0, "opacity": 0.5, "visible": true, "locked": false }],
  "editor": { "hidden": ["shape:shape-ab12cd"], "locked": [],     // the builder view's own state; never changes the design
              "guide": null },           // optional: the guide "Your first plane" while it runs: its step, what was picked and
                                         // whether the paint is still the quick first look ("rough"); all as text, never read by the mod
  "design_hash": "<sha1 of aircraft.json>"
}
```

- `center` of a reference is in the view's plane, in metres: top view (x, z), side view (z, y), front view (x, y). Its
  height follows the picture's shape.
- Shapes become fuselage meshes in `meshes.json` (after the lofted and fixed fuselages), each with its own `fuselages`
  entry, so the game draws them and the flight estimates count them as body (mass, wetted and frontal area). A
  mirrored shape gets a twin "<name> (left)" unless it is its own mirror image.
- Surface types: aileron, elevator, rudder, flap, elevon, flaperon, ruddervator, airbrake, slat (always on the leading
  edge) and none. Leading-edge strips measure their chord from the leading edge.
- **Moving parts.** `motion` is as in `meshes.json`, with `attached_to` (the id of the body or shape it rides on) in place
  of `parent_mesh`.
- **Models of working parts.** A shape with `covers` isn't body: it is the look of that wing or leg. A wing's shape is cut around its control
  surfaces when the plane is saved, unless a surface has shapes of its own (`surface`). What it has no shape for the wing draws itself.
- **Recipes.** A shape with rounded edges, copies or a pipe keeps the steps it was made in, so the builder can change them
  later. `vertices` and `faces` of the shape already hold the result: a tool that only reads planes can skip `recipe`, and one
  that changes the shape's corners itself should take it out. The steps, each optional, in this order:
  - `vertices` and `faces` of the recipe: the piece before the other steps, in the shape's own space (none for a pipe).
  - `pipe`: `points` in the shape's own space, `ups` (per point, the way out of the skin), `width_m`, `height_m`, `sides`,
    `curved` (a smooth line, or straight pieces).
  - `round`: `width_m`, `steps` and `edges`, pairs of the piece's corners (null: every sharp edge).
  - `copies`: `kind` ("row" or "ring"), `count` with the piece itself, `spacing_m` and `along` for a row (back, forward, out, in, up,
    down or round), `degrees` and `around` for a ring (the part it goes about, null: the one it stands on), `follow` (they
    stand on the skin) and `places`: per copy [x, y, z, qx, qy, qz, qw] from the piece, in metres, before the shape's own turn.
- **Points along a wing.** Each of a wing's `stations` sits at `at_pct` of the span (0 root, 100 tip) and has a depth of its own (`chord`, m), `back` (how far its front edge
  lies behind the straight line from root to tip, m; negative is ahead), `rise` (how far it stands above that line, m; sideways on a fin), `twist_deg` against the root,
  `thickness_ratio` and `camber`. What is missing follows the straight line, so a point with only `at_pct` changes nothing. At most twelve count; `curved` rounds the edges
  through them. In `aircraft.json` each stretch between two points is a panel of its own with the wing's name, its tip edge on the next one's root edge. A wing that turns
  as a whole (`moving`) or tilts (`tilt_from`) runs straight and leaves them out.
- Jets made in the engine builder have a `design`: what the engine is made from. Its thrust, fuel at every speed and height, weight and size
  follow from it, and `thrust_kn`, `afterburner_kn` and `diameter_m` beside it are what came out. `airflow_kg_s` is the air through the whole engine standing
  still at sea level, `bypass` the air round the core for each kilogram through it (0: no fan), `fan_pressure` and `pressure` how much the fan and
  fan and compressor together squeeze it, `turbine_k` the most heat before the turbine, `hot_reserve` (1 to 1.25) how much of that is kept back on the ground,
  `afterburner_k` the afterburner's heat (0: none; both in kelvin), `year` when it was made. `fan_stages`, `compressor_stages`
  and `turbine_stages` are rows of blades, `blades` the last compressor blades' metal (`aluminium`, `steel`, `titanium`, `nickel`), `nozzle` is `round`, `moving` or `flat`, and
  `open_nozzle` says whether it widens again behind its throat. What is missing or null is picked to fit. In the builder's file `design_ask` keeps the easy answers the
  design came from: `use` (`fighter`, `trainer`, `bomber`, `cargo`, `drone`), `fan_m` (the fan's width in metres), `far` (0 fast to 1 far), `afterburner`, `nozzle`, `year`.
- Propeller engines made in the engine builder have a `prop_design`; `power_kw`, `prop_diameter_m` and the thrust beside it are what came out. `kind` is `piston`, `turboprop`
  or `electric`, `year` when it was made. Pistons: `layout` (`v`, `line`, `radial`, `flat`), `cylinders`, `bore_m` and `stroke_m` (how wide a cylinder is and how far its piston
  goes), `rpm`, `squeeze` (how much a cylinder squeezes its air), `blower` (`none`, `geared`, `two-speed`, `slipping`, `turbo`), `boost` (atmospheres in the inlet pipe),
  `boost_to_m` (how high it holds that), `charge_cooler`, `liquid` (cooled by liquid; null picks). Turboprops: `airflow_kg_s`, `pressure`, `turbine_k` as for jets. Electric:
  `motor_kw`. The propeller: `blades`, `prop_m` (how wide), `gear` (its turns for one of the engine; null picks). In the builder's file `prop_ask` keeps the easy answers the design
  came from: `kind`, `use` (`light`, `trainer`, `fighter`, `cargo`, `racer`), `power_kw`, `high` (0 strongest near the ground to 1 up high), `year`, `layout`.
- Ramjets made in the engine builder have a `ram_design`: `mouth_m` (how wide its mouth is), `best_mach` (the speed it is made for), `burner_k` (how hot it
  burns), `cone` (a pointed cone in the mouth) and `year`. The thrust beside it is what it gives at that speed, 11 km up. In the builder's file
  `ram_ask` keeps the easy answers it came from: `thrust_kn`, `best_mach`, `year`.
- Rockets (`variant` `rocket`) have a `rocket_design`: `mix` (`peroxide`, `peroxide-alcohol`, `peroxide-kerosene`, `acid-kerosene`, `oxygen-alcohol`,
  `oxygen-ammonia`, `oxygen-kerosene` or `oxygen-methane`), `pressure_bar` (where it burns), `throat_m`, `bell` (how many times wider in area its end is than
  the throat), `chambers` and `year`. The thrust beside it is on the ground; it grows as the air thins. It burns the plane's fuel, oxygen counted in.
  `rocket_ask` keeps the easy answers: `thrust_kn` (on the ground), `high` (0 for near the ground to 1 for the edge of space), `year`, `mix` (null picks).
- Engine `variant`: turbojet, turbofan, ramjet, rocket, piston, turboprop or electric (propellers), turboshaft. With `"sizing": "designed"` a jet's dry thrust is 0.1697 · A · (turbine_temp_k − 300)^1.766 N, A being
  the area of its diameter; an afterburner adds 55 %.
- Converted planes' bodies stay fixed `"mesh"` fuselages; the builder can turn one into an editable shape.
- Models imported as shapes are turned to the plane's axes. Which way is up and where the nose points comes from the player, else
  from the file, else from the shape itself (a plane is even left and right, with its fins at the tail); failing all, the nose is
  the file's +x and y is up, as Flyout reference models are drawn. Without units in the file, models longer than 60 m are shrunk by
  tens. The result is centred.
- Version 1 files (`openplane-builder/1`) open as version 2: they have no shapes, references or editor state, and every
  other new field defaults to version 1's behaviour, so they regenerate exactly the same `aircraft.json`. Files of a
  newer builder version open as fixed shapes.

## Compatibility

Readers must ignore keys they don't know. Writers must not change the meaning of existing keys within `openplane/1`.

## Plane packs

A plane pack is an ordinary `.zip` holding `.oplane` files (in any folders; other files are ignored). OpenPlane's Share
screen makes one with the chosen planes, reference pictures left out, each plane stored uncompressed (it is a zip
already). Importing a pack imports every plane in it: a plane already present with the same `id` and the same contents
is left alone, and one with the same `id` but other contents is moved to "Deleted planes" and replaced, so every player
who imports a host's pack ends up with the host's version. A `.zip` with no `.oplane` in it is treated as a zipped
Flyout craft folder instead.
