# OpenPlane guide

Back to the [front page](../README.md).

## Download and install

- **The app (Windows):** download `OpenPlane-<version>-win-x64.zip` from the Releases page, unzip it anywhere (for
  example your Documents folder) and run `OpenPlane.exe`. Nothing else to install: .NET is included. The app isn't code
  signed yet, so Windows SmartScreen may say "Windows protected your PC": choose **More info**, then **Run anyway**. Each
  release lists the SHA-256 of its files in `SHA256SUMS.txt`, so you can check your download.
- **Starter planes without the app:** `OpenPlane-starter-planes.zip` holds the four starter planes; unzip it into the
  game's planes folder (below).
- **Two modern jets:** `OpenPlane-Sabrewing-jets.zip` holds the OP-5 Sabrewing in four paints and the OP-5S, its stealth
  version. Import the zip in the app, fly them, or open them in the builder to see how they were made.
- **The mod only (NOMM, Steam Deck, servers):** with NOMM, install OpenPlane from its list (it is in the NOMNOM
  registry); NOMM adds Blueprinter too and uses `OpenPlane-nomm.zip` by itself. By hand: unzip
  `OpenPlane-mod.zip` into the Nuclear Option folder (the one with `NuclearOption.exe`) and install
  [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases) 2.2.1 or newer. Use one or the other: the OpenPlane
  app sees a copy NOMM installed and leaves it to NOMM.

## Steam Deck, SteamOS and Linux

The app itself is untested there. The mod works under Proton: install it with the
separate mod download (or copy it from a Windows PC), copy your `.oplane` files into the game's planes folder (below),
and add this to Nuclear Option's launch options in Steam once so mods load under Proton:
`WINEDLLOVERRIDES="winhttp=n,b" %command%`

## For players

1. Open the OpenPlane app. On first run it finds Nuclear Option and offers to install the OpenPlane mod
   (it installs BepInEx 5 and Blueprinter if you don't have them, or works alongside NOMM if you use it). A "Getting
   started" checklist on My planes walks you from there to your first flight and your first shared plane.
   No Flyout planes? **Add starter planes** gives you four ready-made ones (the OP-1 Wren trainer, OP-2 Kite fighter,
   OP-3 Heron bomber and OP-4 Lanner strike fighter). They are the same for everyone, so they also match in multiplayer.
2. **Convert:** pick Flyout planes and press Convert. Each one gets a short report of what changed. Converting a craft
   again makes a new plane, unless you tick "Replace": then the plane converted from it before moves to OpenPlane's
   "Deleted planes" folder (you can bring it back). Planes you built are never replaced.
3. **Build:** start from a template or a blank plane, shape it in 3D, and watch the six numbers
   under it: an arrow shows what each change did, and a press on one shows what would help. Press **Test fly** to save and start Nuclear Option straight into Free Flight on Heartland, already flying
   your plane (in the air over an airbase, or in a hangar: choose in Settings). Unsaved work is kept as a draft for each plane, listed
   under My planes and Build, so you can continue it later.
4. Your planes appear in the hangars that offer their base plane (for example, jets where the FS-12 Revoker is
   offered). The base plane is picked by size: the stock plane closest in length and weight to yours.
5. **Work with Blender:** install the add-on (`OpenPlane-Blender-<version>.zip` from the releases page: in Blender, Edit > Preferences >
   Add-ons, the arrow at the top right, "Install from Disk"). "Send to OpenPlane" and "Get from OpenPlane" are in the sidebar of the 3D view
   (N). Tick "Send each time I save" and the plane in OpenPlane follows every Ctrl+S.
6. **Use it elsewhere:** the arrow beside "Save as" saves the plane as a `.glb` model for Blender, Godot, Unity or Unreal: real size, named
   parts, paint, and an animation for everything that moves. The game engine pack adds lighter copies and collision shapes.
   There is a version for FlightGear too, which flies with the plane's own numbers.
7. **Share:** export a plane as one `.oplane` file and send it to friends; they import it with the app (drop it on
   OpenPlane, use Import, or double-click it once "Double-clicking a .oplane file opens it in OpenPlane" is ticked in
   Settings). Tick several planes on the Share screen to send them as one **plane pack** (a `.zip`). Importing a plane
   you already have changes nothing; a plane pack also updates older versions of the same planes (the old ones go to
   "Deleted planes"). Liveries and missions for OpenPlane planes can go on the Steam Workshop through Nuclear Option's
   own uploader, tagged "Mod Required" (Shockfront said that's fine). Uploading plane files themselves to the Workshop will come once the game's
   developers agree.

Nuclear Option loads planes when it starts: after saving or importing a plane, restart the game to fly it.

### The builder

The builder works like a 3D modelling program (Blender's keys, if you know them), but every action also has a labelled
button, so a mouse or the Steam Deck's trackpads are enough. Press `?` in the builder for the full list. Any key can be
changed in Settings, **Builder keys** (handy on a laptop without a number pad). Can't find something? **F3** finds every
tool, part and setting by name. Every save keeps the plane as it was before; the clock beside Undo brings one back.

- **Select:** click a part, Shift+click to add, Ctrl+click to add or take out, drag on empty space for a box. The
  outliner on the right lists every part with eye (hide) and lock buttons; double-click a name to rename it.
- **Move, rotate, scale:** G, R and S (or the tools on the left). While moving, X, Y or Z locks an axis, typing a number
  sets an exact value, Ctrl snaps to the grid, Enter or a click confirms, Esc or a right-click cancels. Shift+G puts a part on
  the skin, Alt+G lays it flat on the skin right where it is; the arrow beside the magnet picks what moves snap to (grid, skin, edges, points).
- **Edit mode (Tab):** reshape a fuselage ring by ring or vertex by vertex (extrude a ring with E, add one with Ctrl+R,
  proportional editing with O, cross-section presets), edit a shape's vertices, edges and faces (extrude, inset, loop
  cut, merge, subdivide), or drag a wing's corners and set its sweep, dihedral and twist. Edits mirror across the
  centre line while X mirror is on. A ring can have its own cross-section ("Blended shoulders" runs out into a thin edge, the
  way a fighter's wing grows out of its body), stand off to one side or lean, for raked intakes and slanted nozzles.
- **3D models:** bring in what you made in Blender or another program: `.glb`, `.gltf`, `.fbx`, `.obj` or `.stl`, and
  CAD files (`.step`, `.iges`) at their exact size. Parts keep their names, colours, glass and pictures, and doors that move in the file move in the plane. A window
  shows the model first: turn it, set its size, pick the parts, and mend holes and turned faces with one button. The game
  gets a lighter copy of a big model; the full one stays in the plane's file. One press makes its wings, tail, fins and
  landing gear real ones that fly and move, with the look you gave them.
- **Shapes:** boxes, cylinders, spheres, cones, capsules and glass canopies. Shapes and models count as part of the body for
  weight and drag. A
  fixed body from a converted plane can be made editable too. Round the edges of a shape, copy it in a row or a ring, or
  click out a pipe, wire or flat strip that follows the skin; every number stays with the plane, so you can change it later.
- **Details:** aerials, vents, lights, hatches, gear doors that open with the wheels, nozzle petals, gun mouths, tail hooks
  and more, clicked onto the skin. When you change the body or a wing, the app tells you which details no longer sit on it,
  and one tap takes them along.
- **Balance:** put the centre of gravity where you want it, or press "Balance it for me". It says in plain words how the
  plane will feel.
- **Reference images:** add a top, side or front picture (or drop it on the builder), set its scale by clicking two
  points a known distance apart, and trace over it. Pictures are saved with the plane but left out when you share it,
  unless you tick "Include reference images".
- **Views:** Top, Front, Side and 3D buttons (number pad 7, 1, 3), perspective or orthographic, quad view, X-ray,
  wireframe and a measuring box. Middle-drag or Alt+drag orbits, Shift+middle-drag or right-drag pans, the wheel zooms.
- **Flight numbers** (weight, balance, neutral point, stability margin, thrust to weight, stall speed) update as you
  work; the flight check offers one-click fixes such as moving the wing or placing landing gear, and finds parts that
  hang in the air, guns and stations with nothing round them, nozzles without an engine and broken hinges. Its **Takeoff** panel
  shows the run the plane needs against every Heartland runway, whether its elevator can lift the nose, and fixes
  for both (a bigger elevator, more thrust).
- **Paint:** one-click schemes (air-superiority grey, navy, desert, olive, arctic, bare metal, trainer red and more),
  any colour, finish and glass of your own, or a brush to paint straight on the plane, with patterns and mirroring. The skin
  gets panel lines, rivets or stealth panels on top, new or worn. "Draw the skin" adds panel lines that follow your plane's
  frames, ribs and spars, with screws, hatches, oil and service lettering, in one press and over any paint.
- **Cockpits:** fit a whole cockpit (seat, panel, screens, dials, stick, consoles) made to the width of your plane, with a
  canopy that fits the body: four kits, up to a modern strike fighter with square screens and a side stick. Or place each
  switch, screen and placard yourself.
- **Wing sections:** camber, reflex, sharp fronts and thinner tips, with a drawing; they change lift and trim.
- **Engine builder:** pick an engine and press "Design this engine". Say what it's for and how strong, or change every part
  yourself: jets with fan, compressor and afterburner, piston engines, turboprops, electric motors, ramjets and rockets, cut
  open in 3D. A test stand runs it at any speed and height, and your plane flies with what you made. "My engines" keeps
  them for your other planes, with 24 ready-made ones to start from.
- **Fly here:** flies your plane inside the app in seconds, saved or not, with keys, mouse or a gamepad. Its weapons weigh and
  drag there, and Space fires or drops them at the targets past the runway (Tab takes the next one). "Check the numbers"
  flies set manoeuvres and puts the result next to what the builder says.
- **Wind tunnel:** smoke round your plane at any speed, height and angle, and colours for push and pull, shock drag, heat,
  radar and weight.
- **Compare:** two planes at the same scale, side by side or on top of each other, with every number next to the other's.
- **Moving parts:** any shape can turn, slide or spin with the gear, airbrake, canopy, weapon bay, throttle, speed or stick.

In the game your plane looks as you made it: its own colours, finishes and glass (or the stock plane's livery, if you
tick "Use the stock livery" or never painted it), its cockpit interior, working instruments (gauges, horizon and compass read the real
plane; screens can show a live flight, engine or navigation page; levers can move with the throttle, the gear or the
stick), its lights (strobes and beacons blink), and you fly from its own cockpit, at the eye position you set.
Converted Flyout planes keep their colours, painted markings, glass, cut-outs, shape parts, instruments and lights; OpenPlane draws its own
instruments and cockpit seat in place of Flyout's models.

Weapons hang where you put hardpoints: the stock plane's weapon stations move onto them, stations with no hardpoint
aren't offered (a plane without hardpoints carries only its guns), and stores too heavy for your plane's weight aren't
offered either. The stock guns fire from your guns' positions, at your guns' rate of fire.

It flies as you set it up: its control surfaces move as far and as fast as set in the builder (on the stock plane's
surfaces they ride on, within 0.4 to 2 times the stock travel), wings can move as a whole (stabilators, all-moving
V-tails, turning fins), the fly-by-wire keeps to your g and angle-of-attack limits and answers the stick the way you chose, fuel
sits in the tanks you placed, a wing you gave a strength breaks at that many g, armour covers the areas you picked, its engines give
your dry and afterburner thrust, and each landing-gear leg steers and brakes as you set it (planes converted from Flyout keep the
stock plane's steering and brakes).

The stock plane's landing-gear legs stand under your wheels: moved sideways, and the nose leg also along the plane; the
wheels keep the stock plane's size and height. If you place more wheels than the stock plane has legs, the rest get legs made
like them.

**Weapons:** each hardpoint carries only the weapon kinds you tick for it (heat-seeking, radar or air-to-ground
missiles, bombs, rockets), and the plane's settings have a "Never carries" list (for example no heat-seeking missiles,
or no nuclear weapons) for every station at once. Each gun becomes the game's gun nearest the calibre you set, with the
same weight of ammunition, and "Hide the barrel" keeps a nose gun out of the cockpit view (it still fires).

**Decals:** Add, Decal, pick a PNG or JPEG and click the plane where it goes: roundels, numbers, nose art. In the game
the picture is wrapped onto the skin it faces (body and wings), with a copy on the other side if you like.

**Flying wings:** a "split rudder" control surface at the wingtips yaws the plane by drag (it opens on one side, and on
both at idle as an airbrake), so a plane without a fin can steer.

**Swing wings:** a wing can sweep back in flight (its pivot, how far, and whether speed or the pilot sweeps it).

**Hovering:** a propeller engine with "Tilts up to hover" ticked makes a tilt-rotor, and the wing can tilt with it.

**Sensors and stealth:** radar (reach and how far to the side it looks), infrared search, targeting pod, radar warning, flares
and chaff, and a jammer are your plane's own. Its radar size comes from its shape, seen from every side, and coatings, hidden
intakes and shielded exhausts lower it, for weight and price.

**Turrets, bays and your own weapons:** turrets on the back or belly find and shoot targets by themselves, weapon bays get
doors cut into your plane's belly, and you can shape your own missiles and bombs, which fly with the seeker of the game's
nearest weapon.

**Own airframe (experimental, Settings):** a plane normally keeps its stock plane's hit boxes and damage parts, so in combat it
is hit where the stock plane's wings, tail and engines would be. On its own airframe it flies on, and is hit on, its own
wings, tail and body, and wings can fold when parked.

The numbers under the 3D view estimate **performance**: top speed, turn, slowest speed, range, radar and balance (press one for
what it is made of; the flight check has climb, ceiling and corner speed too). They are estimates from the shape, weight and engines for comparing designs; the
game's own flight can differ.

### Helicopters (experimental)

You can design helicopters: Add, Rotor (main rotor, tail rotor, ducted fan, NOTAR tail, or a coaxial or
tandem pair), a turboshaft engine and skids, or start from one of the helicopter templates. It shows how the
helicopter hovers (power to hover against the engines' power, hover ceiling, top speed, tip speed, blade and disc
loading) and whether its tail cancels the rotor's torque. In the game they are built on the stock SAH-46 Chicane or UH-90
Ibis and use its rotor physics: two main rotors or more (front and back, side by side, on one mast, or up to eight anywhere) each lift where you placed them,
with the number of blades you gave them (2 to 8), and turn so that their torques cancel. Everyone
in a game needs the same setting for them (Planes, Helicopters in the mod's settings; on unless you turn it off).

### Multiplayer

- **Everyone in a game needs the same OpenPlane planes**, because the game sends planes over the network by number.
  OpenPlane adds a fingerprint of your planes to the game version, so the server browser only shows lobbies where
  everyone has the same set. Joining by IP address (direct connect) checks it too: a player with different planes
  gets a message saying so instead of joining.
- **Getting the same planes:** on the Share screen, "Playing together" shows your plane set (as of the game's last
  start) and **Share all as a pack** saves every plane in one `.zip`. Friends drop it on OpenPlane and restart the game.
- **Host settings** (Settings, "Multiplayer: games you host"): a host can switch OpenPlane planes off, or keep out
  planes with more thrust for their weight or more weapon hardpoints than a limit. They apply to the games your computer
  runs (single-player, a lobby you host, or a dedicated server started from that game folder): the planes are hidden
  in every hangar for everyone, using the game's own mission restrictions. A mission that bans a stock plane also bans
  the OpenPlane planes built on it.
- The host's weapon check counts what an OpenPlane plane can really carry, so players aren't charged for, or flagged
  over, weapons that don't fit.

## When something goes wrong

Settings, "Help and problems", answers the common questions (a plane missing in the game, no lobbies, SmartScreen, a
blank window) and has **Copy a problem report**: versions, what OpenPlane found, what the game did with each plane and the
mod's log lines, with your Windows user name and folders replaced so it's safe to post. Paste it into a GitHub issue.

## How it works

- **The OpenPlane app** is the only thing you open. It converts and builds planes, and installs the mod for you.
- **The OpenPlane mod** runs inside Nuclear Option. It is a [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases)
  add-on (BepInEx 5) and needs Blueprinter 2.2.1 or newer. At startup it loads every `.oplane` file from the game's
  planes folder, and from the planes folder you chose in the app, if you chose one (the app writes it into the mod's
  settings as `ExtraAircraftFolder`). The game's planes folder is
  `%USERPROFILE%\AppData\LocalLow\Shockfront\NuclearOption\OpenPlane\Aircraft` on Windows and
  `~/.local/share/Steam/steamapps/compatdata/2168680/pfx/drive_c/users/steamuser/AppData/LocalLow/Shockfront/NuclearOption/OpenPlane/Aircraft`
  under Proton. Each plane is built on a copy of a stock airframe: the stock cockpit, systems, gear and weapons stay;
  the outer shape is replaced by the design's, and every lifting part, the thrust, weight, fuel and balance (with and without
  weapons) are retuned to match the design. Each plane is known in the game by its plane id, so a shared plane is the same plane on every
  computer.
- **OpenPlane.Core** is the shared code: the [`.oplane` format](FORMAT.md), the Flyout converter, flight
  estimates and the three-view preview.
