<document-info>
Instruments add-in — the binding spec. Source of truth = the owner-approved design artifact
https://claude.ai/artifact/RLUxfZaiNZETb6dMEaLQ2L (version "Mockups v1", 2026-11-26) PLUS the owner's
answers to its 13 decisions (below), which OVERRIDE the artifact wherever they differ.
Reviewers check code against THIS file as well as for correctness. The goal is reached only when ALL
code matches this spec, and placement + jig have actually RUN in Revit (compiling is not conformance).
Durable copies of the page: `docs/instruments/design-artifact-v1.html` (as approved) and
`design-artifact-v2.html` (answers applied, changes marked, v2 questions). Where v1 and this file differ, this file wins.
</document-info>

<v2-open-questions>
Asked on artifact v2 and on the owner-decisions page https://claude.ai/artifact/LgNh49Ao35Dw5pfiwJ4gfA. ANSWERED by
the owner on 2026-11-26; the answers below are binding and override the artifact and the sections further down where
they differ.
- NN seeds → one generated NN profile per pipe class (C02, C03, C08, C08_10_50, C08_65_500, S02, S03), each
  instrument's takeoff = that class's `_TAP` pipe type.
- Remembered angle (decision 7) → keep the number θ; candidates {θ, 360°−θ}; use the one whose world radial is closer
  to the last placed instrument's world direction (a reversed pipe mirrors the cross-section, so 360°−θ is the correct
  "flip"; 0°/180° never change). Lean flips when dot(newAxis·lean, lastAxis·lastLean) < 0.
- Connect parts (ConnectTo) → NO, parity with today (parts positioned only; the takeoff is connected by Revit).
- Extracted Pipe command → two commands, "Branch stub" (standard) and "Branch stub NN", each the old Pipe case moved as
  is. `04 NN_Schedule.cs` stays (the NN variant uses it).
- Commits → checkpoint commits on `feature/instruments`, no push.
- Seeds on X: → the panel offers "Install starter profiles" when the folder is empty; nothing is written to X: by the
  agent.
- N3, direct Revit calls during a pick → NO exception: the dial and arrows turn the preview and the panel's "Place here"
  commits, in every view. Every Revit call, preview redraws included, goes through the dispatcher. The live cursor jig
  that was kept dormant has been DELETED (round-2 answer D5).
- N1, dial vs cursor on a pipe flat on screen → the dial takes over until the next pick. Lapsed with the cursor jig (D5):
  the dial and arrows set any angle in every view, which is what decision 11 asks of the dial.
- N2, which failures end a run → only a model Revit will not let us change (read-only) ends the run, like a failed pipe
  pick. (Its other half, a refused placing click switching to "Place here", lapsed with the cursor jig, D5.)
- N5, the older projects' build failures (MEPUtils-2022/-2024 `#nullable` under C# 7.3, ModelessForms-2025 in a CLI
  build) → fix them on this branch.
- N6, the placement loop → move it into Core behind a step port, after the live test. DONE 2026-11-26 after the owner's
  run ("the addin works fine"): Core `PlacementRun` (the loop, run state, row retry, fit checks, flip warnings, N2
  recovery) and `PosePreview` (what a pose shows) behind `IPlacementSteps` (pick, capture a lean, show, move, hide,
  build; each one dispatcher job), implemented by the edge's `RevitPlacementSteps`. Unit-tested with a fake step port.
  Two review passes (2026-11-26/27); the dormant cursor jig deleted as part of it (D5).
- N7, the small items listed on the page → accepted as they are.
- Round 2 (decisions page, answered 2026-11-27):
  - D1: the old CreateInstrumentation command STAYS for Revit 2022/2024 (`#if !REVIT2025`) until Instruments is built
    for them. Approves the switch-over deviation.
  - D2: Revit 2025's MEP menu slots 6/7 run "Branch stub" / "Branch stub NN". Approves the switch-over deviation.
  - D3: production button = MyRibbonPanel ("MyRevitAddins") now; the Norsyn tab when NorsynApps is deployed to X:.
    Approves the switch-over deviation.
  - D4: the owner rebuilds and publishes ModelessForms-2025 from their machine (it has the IssuesManager packages).
  - D5: the dormant cursor jig is DELETED as part of N6: `CommitBy`, the view click (`ViewClick`, `CursorTracker`),
    the cursor maths (`CursorAngle`, `CursorGate`, `ViewWindow`), the dial take-over (N1) and the refused-click switch
    (N2). The panel dial and arrows turn the preview and Place here commits; `Dial` stays.
  - D6: a 45° single or hedgehog picked near a pipe end with its lean toward that end is NOT retried with the other
    lean: the start lean must fit (as the jig preview capture says); the pick fails with the reason.
  - D7: publish the N6 build to X: once its review passes; the owner then tests that build.
- Live results, Revit 2025, 2026-11-26 (model Veddelev, profile "Norsyn standard", builds rolled back):
  - Chain building: all 7 instruments on a horizontal DN100, a vertical DN65 and a sloped DN200 pipe, at 0/90/180/270°
    and with the lean flipped, plus the ROW and HH groups: every takeoff connected to the host, every part mated with a
    0.0 mm gap and opposite connector directions, 45° members at 45° to the pipe, ROW olets 150 mm apart, HH at
    0/70/180/250°. The new `takeoff.size` path works. Angle 0 points up on a horizontal pipe; on a sloped pipe upper
    parts can land on a lower level (the old command's level rule, kept).
  - Preview capture: every plan captured, including both leans and the groups; nothing left in the model.
  - Part Rolls: our top instruments keep one orientation relative to the pipe at every angle. The old command's
    placements in the model vary per placement; ours matches the most common TS500 orientation (5 of 11). Rolls stay 0.
  - DocumentChanged: Revit raises it for a rolled-back transaction AND for a rolled-back group, both with no element ids
    (the group one even when it undid a committed transaction), so the model source's filter is right.
  - `GetServer(Id)` returns the registered server object itself, so Unregister by identity works.
  - The owner's run: the preview draws and turns in Place-here mode. A preview that reaches past an active section box
    is cut at the box, exactly like model elements (Revit clips DirectContext3D at the section box).
  - NewTakeoffFitting places a takeoff past the pipe end instead of refusing (PT at 2640 mm and TI at 2790 mm on a
    2590 mm pipe, both "connected"), so the row retry never triggered. Fixed by the fit check (jig preview capture).
  - The owner: "the addin works fine". Published to `X:\AutoCAD DRI - Revit\Addins\2025` on 2026-11-26 (see switch-over).
- Live Revit → requested from the owner (Revit 2025 + Rvt.Mcp + model with pipes, NN pipe types, instrument families).
  (The cursor-jig items below — PickPoint, timer ticks, GetCursorPos/DPI, the 4 px dead zone, redraws outside API
  context — lapsed with D5.) Live-only checks queued for it: preview redraw during PickPoint, timer ticks while Revit waits, RefreshActiveView and
  RemoveServer outside API context, rotation direction on screen, the 45° landing, DPI, plan views, PressEscape, focus,
  the starter profiles' part Rolls (all 0 today; the design page shows the TT 45° Sitrans_TS500 at `rollDeg: 90` —
  measure, don't guess), the two-lean preview capture and the row-direction retry, each part's level (a tall chain
  that rises past a level), and that a placement or a pipe edit does not make the panel re-count connectors (only
  family/pipe type changes do). From the 2026-11-26 review: PressEscape (posted to the main window) cancels PickObject
  and PickPoint, and the panel's buttons respond during a pick; PickPoint inside the open TransactionGroup; disposing
  DirectContext3D buffers outside API context (dial clicks, cursor ticks, Hide at session end); ExternalEvent.Dispose
  at session end; whether a turn around the pipe is a rigid move for an asymmetric olet; whether Revit raises
  DocumentChanged for rollbacks (ignored either way) and reports family types as modified on a Family rename; whether
  NewTakeoffFitting refuses an axis that crosses the centre line past the pipe end (answered: it does not, so the fit
  check refuses it; still to see: whether Revit builds a 45° chain correctly when only its crossing is past the end,
  which would allow relaxing that rule); whether `GetServer(Id)` returns the
  registered server object itself (else Unregister leaves an inert server registered); whether GetCursorPos and
  UIView.GetWindowRectangle share one pixel space under DPI scaling (the 4 px dead zone and the cursor mapping);
  whether the takeoff pipe's diameter parameter takes the size (`takeoff.size` is new: the old command ignored the
  result of `Set`; suspect it first if the first live placement fails with that code).
</v2-open-questions>

<implementation-choices>
Details the artifact left open, pinned while building the core (2026-11-26). They refine the spec; change them here first.
- **Units:** core geometry is millimetres and degrees, world coordinates (X east, Y north, Z up). The Revit edges convert
  feet ↔ mm (`Units`). A `PipeFrame` carries the host pipe's OUTSIDE radius in mm.
- **Pipe frame:** U = world up projected across the pipe; a pipe within sin 1e-4 of vertical uses north (+Y). V = A × U.
- **Roll 0** = the part's In-connector X axis points along the host pipe's downstream axis, projected across the
  connection; when the connection runs along the pipe, along the chain's radial instead. Roll turns clockwise looking
  along the chain (outward). So Roll 0 gives the same head orientation relative to the pipe at every angle and on every pipe.
- **Mating** = rotate In.Z onto −Out.Z, rotate about the connection axis so In.X matches the Roll target, move onto Out.
  (The old NN `createNextElement(..., true)` flag meant "align to the previous Out connector's Z" instead of the line
  between the previous part's connectors; mating always does the former, so the seeds need no flag. Neither old variant
  set the roll.)
- **Single instrument:** its takeoff sits at the picked cross-section; an inclined axis crosses the centre line R·cot α
  before it (the dummy pipe starts there). One function (`TakeoffGeometry`) holds that offset, for the spike to correct.
- **Dial and arrows:** the dial click is ported from the artifact's Mockup B script (end view looking downstream, 0° up,
  clockwise); the arrows turn one snap step. Half a snap step rounds up. The preview starts at the remembered angle.
  They set any angle in every view, plan and elevation included (decision 11's dial). The cursor-to-angle maths, the
  4 px cursor gate and the dial take-over were deleted with the cursor jig (round-2 answer D5).
- **Remembered pose:** the angle per the decision 7 default; lean AND row direction keep their world direction (flip on a
  reversed pipe).
- **Profile file rules:** `schemaVersion` required; a whole number > 1 stops the read with ONE `schema.newer` error
  ("written by a newer Instruments… Update the add-in"), so a newer file's new properties are never reported as typos;
  `1` and `1.0` are the whole number 1, anything else is a problem; unknown properties are reported (typos); `instruments`/`groups` may be absent (empty). Profile name = file name stem (case-insensitive) and must
  be a valid Windows file name; a file whose `name` differs from its file name is listed as broken with the fix.
  Ids: lowercase slug, 1–32 chars, unique across instruments AND groups. Names unique per kind (case-insensitive). Tags
  1–8 chars, not unique. Inclination 10°–90°. Sizes 0 < DN ≤ 2000 mm. Spacing 0 < s ≤ 10 000 mm. Angles and Roll in
  [0°, 360°). An instrument needs ≥ 1 part; a group ≥ 2 members. Row: member 1 has no `spacingMm`, the rest must;
  `angleDeg` optional (0). Hedgehog: `angleDeg` required, no `spacingMm`. Writing leaves out Roll 0 and empty parameters.
  `schemaVersion` must be the whole number 1. Every number must be a finite JSON number: `"15"` (text) is a problem
  listed with the others, not a load failure. A `null` list entry is a problem ("the entry is empty"). Broken JSON
  (`json.syntax`) and a text/list/object of the wrong shape (`json.shape`, e.g. `"name": 2022`) stop the read and give
  ONE problem with the line number, never a .NET type name.
- **Parameter units:** `"mm"` → length, `"deg"` → angle, no unit + number → number, no unit + string → text; anything
  else is a problem. Units match exactly: `""`, `"MM"`, `" mm"` are unknown units.
- **Saving:** Save knows the name a profile was opened under. Saving under another existing profile's name (new or
  renamed, case-insensitive) is refused (`profile.exists`); nothing is overwritten. A rename deletes the old file; a
  case-only rename renames the file. Each save writes a uniquely named temp file, then replaces the target in one move.
  A rename whose old file cannot be removed (read-only, locked on the share) is still saved — the new file is written —
  with a warning that names the old file; a retry is then an ordinary save, never `profile.exists`.
- **Jig preview capture:** per pick, the chains are captured at the start pose. A turn around the pipe and a row-direction
  flip are rigid motions of that capture. A lean flip is NOT (each part's Roll-0 reference follows the pipe axis, so parts
  after an angled part and the olet saddle change), so a plan with an inclined member is captured for both leans and the
  flip switches between them. The start lean must fit; the other lean may not (near a pipe end): flipping to it then
  shows no preview and says why, and placing there is refused. A row whose capture fails at the start
  direction (a member past the pipe end) is tried once in the other direction before the pick is reported as failed.
  Fit check (live finding, 2026-11-26): Revit's NewTakeoffFitting does NOT refuse a takeoff past the pipe end; it builds
  it in the air and reports it connected. So the add-in checks the fit itself (`PipeFit.Check`, Core): every takeoff
  (its centre plus half its size ÷ sin α, its footprint along the pipe) and every centre-line crossing of an inclined
  chain lies within the picked pipe (0.5 mm slack). It runs before the start lean's capture (so the row retry triggers),
  on every row or lean flip (no preview and "PT would reach 58 mm past the downstream end of this pipe. Flip back to
  place."), and before placing (refused, nothing built). The other lean is captured WITHOUT the check, because whether
  it fits depends on the row direction it is shown with; it is judged at the live pose (review, 2026-11-26: a failure
  cached at the start direction was replayed after a row flip with a false reason). Place here refuses a pose that the
  preview refuses, for either reason (`PosePreview.Placeable`). The build job checks once more against the pipe as it is
  then, because Revit is idle while the panel waits and the pipe may have been moved, turned, reversed, resized or
  shortened past the pick (`PipeFit.Unchanged`: "The pipe changed since it was picked (moved, turned, resized or
  shortened). Pick it again."). A dispatcher failure (Revit busy, or an unexpected exception in the job) says nothing
  about the fit: it never triggers the row retry and never marks the other lean as unfit; the pick fails with it. A
  turn around the pipe never moves a takeoff along it, so it needs no check.
- **Placement run state:** the panel counts as placing from the Place click until the run ends (also while Revit waits
  for the first pipe pick): Place and the list are disabled, the panel refuses to close, Stop works at every pick. The
  jig's status line (with its kind: info / warning) is the panel's one status line while the jig shows; what the panel
  says during a run goes there, and what the run says before the jig shows goes to the panel's line. A pick that can't
  be placed (not a straight pipe, the preview or the chain does not fit, Revit refuses the chain) is reported and the
  next pick starts (decision 12). Only no pick possible at all (no model, a view that can't be used) or a model Revit
  will not let us change (read-only) ends the run (owner answer N2).
  The profile editor may read the model between placement steps: each read is one short dispatcher job, and only
  types not counted yet are counted, so it is not deferred like the panel's read.
- **Editor footer scope:** the model line counts the types of the SELECTED item, as mockup C ("✓ All 3 types found" for
  TT while TI is ▲): an instrument's pipe type + parts; a group's member instruments; with nothing selected, the profile.
- **Model rules** (missing family/pipe types, a 1-connector part not last, a part with no pipe connectors) are NOT load
  rules: a profile opens in any model; the family check and the editor apply them (`ModelCheck`).
- **Starter profiles:** "Norsyn standard" + "NN 2022 C02/C03/C08/C08 10-50/C08 65-500/S02/S03", each with today's chains,
  a "Temp. transmitter 45°" and the mockup groups (ROW TT + PT + TI at 150 mm, HH 4 × TT 45° at 0/70/180/250).
</implementation-choices>

<scope>
- Revit 2025 / .NET 8 ONLY. net48 (Revit 2022–2024) compatibility is deferred until a client needs it.
- Replaces MEPUtils `09 CreateInstrumentation/01 CreateInstrumentation.cs` and `01 CreateInstrumentation_NN_2022.cs`
  (both the hard-coded chains and the Top/Bottom/Front/Back/Left/Right cube placement).
- Best and latest tech in the main code. The surrounding codebase is NOT idiomatic; do not copy its style.
</scope>

<glossary>
- **Profile** — a named set the user picks in the panel (e.g. "Norsyn standard", "NN 2022"). One JSON file. Holds instruments and groups.
- **Instrument** — one placeable chain with a tag (PT, TT…) and a name. A takeoff followed by parts.
- **Takeoff (mount)** — how every chain starts: an olet made by `NewTakeoffFitting` from a dummy pipe of the
  instrument's own (fixed) pipe type and size. The ONLY mount kind (see decisions 3, 4, 10).
- **Part** — one family type in the chain. Connects to the free (Out) connector of the part before it.
- **Group** — several instruments placed in one go. Layout = **Row** (spaced along the pipe) or **Hedgehog**
  (all centre lines meet at one point on the pipe centre line).
- **Angle** — turn around the pipe axis. 0° = up, 90° = right when looking downstream (pipe draw direction). Clockwise looking downstream.
- **Inclination** — angle between the chain axis and the pipe centre line. 90° normal; 45° angled. Per instrument.
- **Lean** — for inclination ≠ 90°: whether the chain tips downstream or upstream along the pipe.
- **Jig** — the live preview while choosing the angle; snaps to a step (5/10/15/45/90°).
</glossary>

<owner-decisions>
1. **Location:** new add-in `Instruments` = `Instruments-SHARED` + `Instruments-2025`; own button on the Norsyn tab via
   `[DevReloadButton]`, referenced from `NorsynApps-2025` like the PCF exporter.
2. **Profile storage:** FIXED shared folder for everyone: `X:\AutoCAD DRI - Revit\Instrument Profiles\`. One file per profile.
3. **Takeoff pipe type:** a rule per instrument, baked into the instrument (fixed pipe type name + size), like its parts.
   NO selection at placement (the NN schedule picker is gone).
4. **45°:** ALL owner's taps can sit at 45°. A 45° instrument just creates the dummy pipe at 45° to the pipe centre line;
   the takeoff and all following parts follow. No surface-family mount, nothing special for 45°.
5. **Hedgehog default:** member angles 0°, 70°, 180°, 250° (side pair turned 20° the same way), all 45° inclination.
   The editor lets the user set any angles.
6. **Lean:** chosen while placing via a Flip button in the panel; the last choice is remembered.
7. **Remembered angle:** remember the angle NUMBER around the pipe, BUT because pipes can be drawn in the opposite
   direction, check whether the instrument would point in the general direction of the last placed one; if not, flip it
   180°. (Implementation also applies the same check to the lean.)
8. **Row spacing:** centre to centre of the takeoffs on the pipe, in mm.
9. **Old "Pipe" operation** (olet/tee stub at a chosen size): move to its own small MEPUtils command, behaviour unchanged.
10. **"Add fittings to ML" is DROPPED.** Users extend a chain by editing the instrument and adding parts. The chain code
    MUST handle angled parts (e.g. the air vent: outlet connector at 90° to its inlet) — mating uses connector
    coordinate systems, never the line between a part's two connectors.
11. **Jig in plan/elevation:** when the pipe lies flat on screen, the cursor picks the visible side; the panel dial sets any angle.
12. **After a placement:** keep placing; the next pick starts at once; Esc stops.
13. **C# 15 native unions**, SDK pinned in `global.json` (.NET 11 SDK). Two-type polyfill (`IUnion`, `UnionAttribute`) for net8.
</owner-decisions>

<place-panel>
Modeless WPF window "Instruments", owned by Revit's main window (on top of Revit, not of other programs).
- Profile combo (lists the JSON files in the profiles folder; choice remembered) + "Edit…" (opens the editor).
- Family check when a profile is selected AND when the active model changes: every family type and pipe type the
  profile needs is looked up in the active model. Missing → instrument greyed out, tooltip lists exact missing names;
  a status line counts missing types. Groups using a broken instrument are flagged too.
- Search box filtering instruments and groups.
- List: section "Instruments" (tag monogram, name, chain text e.g. "Tap DN15 → DN15-SM-EL_2022 → Sitrans_P200_2022"),
  section "Groups" (ROW / HH tag, summary).
- Snap step segmented 5/10/15/45/90 (applies to the next placement). "Start at: Last used · <angle>".
- Place button ("Place PT"); double-click an instrument places straight away. Status line.
- During placement (jig): dial (pipe cross-section, end view looking downstream, 0° up, ticks every step, needle at
  current angle; clicking the dial sets the angle), big angle readout + name (Up / Down / Right, looking downstream /
  Left, looking downstream / "N° from up, clockwise"), turn arrows, snap step, Lean row with Flip (only for
  inclination ≠ 90°), key hints ("Place here: place · Stop: stop · Click the dial or the arrows: set angle"), the
  Place here and Stop buttons (owner answer N3), status line.
- Auto-loading missing families from a library: DEFERRED (JSON carries `schemaVersion` so a library path can be added later).
</place-panel>

<placement>
1. Pick a point on any pipe (any slope/direction). The point is projected onto the pipe centre line.
2. A preview appears at the remembered angle (decision 7). The preview is built once per pick: create the chain in a
   transaction, read its geometry, roll back; turning it is then a rigid rotation about the pipe axis.
3. The panel dial and arrows turn the preview around the pipe, snapping to the step; the readout follows (owner answers
   N3 and D5: no cursor jig).
4. "Place here" in the panel places the real chain at that angle as ONE undo step (TransactionGroup assimilated). The
   next pick starts at once (decision 12); Stop (or Esc during the pipe pick) stops.
- Preview tech: DirectContext3D server, redrawn through the dispatcher after each turn. The panel dial / arrow buttons
  turn it and a Place button commits (owner answer N3).
- Keyboard during a pick (e.g. a flip key) is unconfirmed; the panel Flip button works regardless.
- Chain building (kept from today's `CreateOlet` + `createNextElement`):
  - Takeoff: dummy pipe of the instrument's pipe type, at the chosen angle θ around ANY pipe and at the instrument's
    inclination (45° allowed), from the takeoff point, sized to the takeoff size; `NewTakeoffFitting`; dummy deleted.
  - Each part: placed at the previous Out connector; its In connector faces the previous Out connector (connector
    BasisZ opposite), then turned about the connection axis by the part's Roll. Roll makes the head orientation
    deterministic (fixes today's "places the instrument at wrong angle" TODO).
  - In = the family's primary connector, Out = secondary (MEPConnectorInfo). A part with one connector must be last.
  - Parts are positioned only, not ConnectTo'd (parity; see v2-open-questions).
  - Per-part parameter overrides (e.g. hex nipple `connection_diameter1 = 15 mm`).
  - Level: as today (nearest level at or below; fallback lowest) — as a Result, never a throw.
- Groups:
  - Row: first member at the pick, the rest follow along the pipe at centre-to-centre spacing (mm); the whole group
    turns around the pipe together; row direction flips while placing; per-member angle offset (e.g. 180° = underneath).
  - Hedgehog: one point C on the centre line; each member's axis runs from C at its inclination, turned to its own angle;
    it meets the pipe wall at distance R / sin(inclination) from C → takeoff points line up by construction. The whole
    hedgehog turns in the jig; the lean flips as one.
  - One undo step per group.
</placement>

<editor>
Separate modeless window "Instruments · Profile editor", opened from Edit….
- Left: profiles (New, Duplicate, Rename, Delete); unsaved marker; folder shown.
- Middle: the profile's instruments and groups (+ Instrument, + Group, Duplicate; Delete).
- Right (instrument): Name, Tag, Inclination (90° | 45° | Custom) "to the pipe centre line";
  Takeoff: pipe type (picker of pipe types in the model) + size (DN);
  Parts table: # | Family : Type (dynamic searchable picker) | Roll | Parameters | Order ↑↓ | Remove ✕.
  Row 0 = the takeoff (read-only summary). Starts with one row; "+ Add next" appends; ✕ removes.
- Family picker: reads the active model, lists only family types with pipe connectors, grouped by category, filtered as
  you type, shows connector count; footer "N of M family types with pipe connectors in this model". A type in the
  profile but not in the model stays in the row, marked ▲.
- Right (group): Name, Tag, Layout (Row along pipe | Hedgehog).
  Row: members table # | Instrument | Spacing from previous (mm; first = "first, at the pick") | Angle offset | ✕;
  side-view sketch with spacing dimensions.
  Hedgehog: members # | Instrument | Angle around pipe | Inclination | ✕; end-view sketch (drag spokes, snap 5°, or type)
  + side-view sketch showing all centre lines meeting at C.
- Validation as you type (one-connector part must be last, group references an existing instrument, angles/spacing in
  range, names unique…). Save is blocked while problems exist; the list says what to fix.
- Save writes the JSON file; the place panel picks up the change at once.
- Footer: status (e.g. "✓ All 3 types found in the active model"), Revert, Save profile.
</editor>

<profile-file>
One file per profile: `<name>.instruments.json` in the profiles folder. Shape (owner decisions applied):
{
  "schemaVersion": 1,
  "name": "NN 2022",
  "instruments": [
    { "id": "pt", "tag": "PT", "name": "Pressure transmitter",
      "inclinationDeg": 90,
      "takeoff": { "pipeType": "Pipe_Class_C02_15-500_EN10220_SMLS_WLD_TAP", "sizeMm": 15 },
      "parts": [ { "familyType": "DN15-SM-EL_2022: DN15-SM-EL_2022" },
                 { "familyType": "Sitrans_P200_2022: Sitrans_P200_2022", "rollDeg": 0,
                   "parameters": [ { "name": "connection_diameter1", "value": 15, "unit": "mm" } ] } ] }
  ],
  "groups": [
    { "id": "hh", "tag": "HH", "name": "Hedgehog 4 × TT 45°", "layout": { "kind": "hedgehog" },
      "members": [ { "instrument": "tt45", "angleDeg": 0 }, { "instrument": "tt45", "angleDeg": 70 },
                   { "instrument": "tt45", "angleDeg": 180 }, { "instrument": "tt45", "angleDeg": 250 } ] },
    { "id": "row", "tag": "ROW", "name": "TT + PT + TI", "layout": { "kind": "row" },
      "members": [ { "instrument": "tt", "angleDeg": 0 }, { "instrument": "pt", "spacingMm": 150, "angleDeg": 0 } ] }
  ]
}
Loading returns Result<Profile, InstrumentsError> listing EVERY problem (unknown kind, group → missing instrument,
bad numbers…), never throws.
</profile-file>

<architecture>
- Windows (WPF, UI thread): Place panel + Profile editor (compiled XAML) → view models (CommunityToolkit.Mvvm).
- Core (pure C#, no Revit reference, unit-tested): profile model (C# 15 unions), validation → Result, angle/snap/
  remembered-direction/row/hedgehog geometry, pipe fit, JSON mapping (System.Text.Json + DTO layer), and the placement
  loop (`PlacementRun` behind the `IPlacementSteps` port, owner answer N6).
- Revit edges (API thread): family catalog, pipe & point picker, chain builder (takeoff + mate), jig preview
  (DirectContext3D), the placement steps (`RevitPlacementSteps`: one dispatcher job per step).
- The windows NEVER call the Revit API directly: one `IRevitDispatcher` queues work on an ExternalEvent and returns a Task.
  No exception (owner answer N3, 2026-11-26): the preview's moves and redraws go through the dispatcher too. The live
  cursor jig, which would need direct calls while Revit waits in PickPoint, was deleted (round-2 answer D5).
- Decided tech: CSharpFunctionalExtensions (`Maybe<T>`, `Result<T, InstrumentsError>`, `UnitResult<InstrumentsError>`;
  one error record with kind, code, message); System.Text.Json (built into .NET 8); CommunityToolkit.Mvvm 8.4; compiled
  XAML with NO inline styles — all styles in central `revit-shared-utilities-shared/02 Theme/Theme.xaml`, all colours in
  `Colors.xaml` (add the missing control styles there: ComboBox, ListBox, RadioButton, CheckBox, segmented ToggleButton,
  ScrollBar, ToolTip…); dark title bar via existing `ThemeManager.Apply` (DwmSetWindowAttribute P/Invoke); DI by hand
  (one composition root in the command, no container); edges catch specific exceptions and return Result; one top-level
  guard per entry point; throw only for defects; nullable enabled; CS8509 (non-exhaustive switch) is an error.
- Tests: xUnit project for the core: JSON round-trip, validation, angle snap, remembered direction, hedgehog geometry,
  row spacing.
- Repo rules: `docs/agents/RULES.md` (no null / no exceptions as flow control / unions / CSFE) + pointer in `CLAUDE.md`.
  Apply to new code and code touched.
- Lifecycle: an IExternalApplication whose OnShutdown closes the windows (DevReload unload/reload), like the PCF exporter.
</architecture>

<build-order>
1. Spike in live Revit 2025 (preview redraw during a pick, cursor → angle, keys during a pick) → go / fallback.
2. Core + tests. 3. Placement engine; seed "Norsyn standard" and "NN 2022" profiles from today's chains; compare with the
old command. 4. Place panel + jig. 5. Profile editor. 6. Switch over: Norsyn-tab button, old commands removed, rules file.
</build-order>

<switch-over>
Removed: `09 CreateInstrumentation/01 CreateInstrumentation.cs`, `01 CreateInstrumentation_NN_2022.cs` (their Pipe cases
are first moved out to the Branch stub command(s); `04 NN_Schedule.cs` STAYS for the NN variant);
`CreateInstrumentationCommand` + `CreateInstrumentationNNCommand` in `MEPUtils-SHARED/App/CategoryCommands.cs`; menu entries
6 and 7 in `MEPUtils-SHARED/MEPUtils.cs`; entry 6 in `ModelessForms-SHARED/02 MepUtils/MEPUtilsModeless.cs`.
Kept: `03 ListsAndDicts.cs` (ten other tools import it as `lad`). The "Pipe" operation → its own MEPUtils command (decision 9).
New: `Instruments-SHARED` + `Instruments-2025` (+ `Instruments.Core`, `Instruments.Tests`); "Instruments" button on the
Norsyn tab, group "Instrumentation"; new control styles in `Theme.xaml`; `docs/agents/RULES.md`.
Seed profiles: "Norsyn standard" (from CreateInstrumentation.cs) and "NN 2022" (from the NN file; each instrument's
takeoff pipe type baked in).
Done 2026-11-26, after the owner's live run ("the addin works fine") and request to publish. Three points differ from the
text above, APPROVED by the owner on 2026-11-27 (round-2 answers D1–D3): the `#if` instead of deleting, Branch stub in
the menu slots instead of removing them, and the MyRibbonPanel button now (the Norsyn tab once NorsynApps is on X:).
- Removed for Revit 2025 only (`#if !REVIT2025`): the two old command files, the two old commands, and MEPUtils menu
  entries 6/7 and the ModelessForms entry 6. In those menu slots Revit 2025 shows "Branch stub" / "Branch stub NN" instead,
  so the old Pipe operation stays reachable from the MEP menu. Revit 2022/2024 keep the old command, because Instruments
  exists only for 2025. Delete the files outright once Instruments covers the older years.
- Production loads add-ins through `X:\AutoCAD DRI - Revit\Addins\NsRevitAddins-2025.addin` → MyRibbonPanel (panel
  "MyRevitAddins"), not NorsynApps. RibbonPanel-2025 (assembly MyRibbonPanel) references Instruments-2025 (copied next to
  MyRibbonPanel.dll) and shows an "Instruments" button that runs `Norsyn.Instruments.App.InstrumentsCommand` from it.
  Lifecycle gap on this route: no manifest registers `InstrumentsApp`, so its OnShutdown (architecture: lifecycle) does
  not run; the windows simply close with Revit. Wiring it needs an AddIn entry in the shared `NsRevitAddins-2025.addin`
  (the owner's call, with D3).
- Published: `2025\RibbonPanel` (MyRibbonPanel, MEPUtils, PDFExporter, Instruments + its DLLs) and `2025\MEPUtils`;
  the previous folders are backed up in `H:\Backups\NsRevitAddins-2026-11-26`. ModelessForms-2025 is NOT rebuilt here
  (it lacks the IssuesManager packages locally); the owner rebuilds and publishes it (D4), and until then its deployed
  "Create Instrument!" entry stays.
</switch-over>
