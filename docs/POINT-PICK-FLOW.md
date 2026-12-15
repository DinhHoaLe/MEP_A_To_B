# Point-pick workflow — 2026-12-15

This replaces the previous upfront connection/options dialogs.

1. Load the Release DLL through Add-in Manager Manual; run DuctRouteCommand.
2. Select near an unused end of an existing duct. Round and rectangular are supported.
3. Pick consecutive waypoints. They stay on a horizontal plane through the source connector.
4. Press Esc to finish and create the rigid route. Esc before any waypoint cancels without changes.
5. Alternatively click an air terminal to finish. Only then choose rigid or Flex.
   Closing that dialog cancels the entire operation without creating the route.
6. When Flex is selected, no additional point is requested. The terminal's projected
   solid/mesh vertices define a convex footprint (bounding box fallback for families
   without usable mesh geometry). The incoming rigid route stops at its first entry
   into that footprint. Thus the side is determined by the actual route approach,
   including rotated terminals. The endpoint keeps the duct elevation; Flex connects
   it to the actual terminal connector. Existing waypoints remain mandatory.

There is no fixed-length cutback or intermediate rigid adapter. If a transition is
required, Revit handles its physical length at this junction. Concave families use
their outer convex envelope; symbolic-only families use their bounding box. Different
family geometries still need live verification. The legacy TerminalFlex helper is
retained for geometry tests, but Execute no longer calls it.

The rigid trunk keeps the source profile. Flex uses the terminal connector profile
and dimensions. There is no intermediate rigid adapter duct: matching profiles/sizes
connect directly; differing profiles/sizes use a transition between rigid duct and Flex.
Flex is disabled if the model lacks a matching-profile FlexDuctType.

Each fitting checks that the adjoining rigid duct centerlines retain their original
direction and sufficient straight length. Fitting failures roll back the attempt and
try planning with 1.5x, 2x, then 3x fitting clearance (maximum four attempts including
the original). Requested waypoints and clash checks are retained. Regeneration failure
aborts without retry. This is bounded recovery, not a guarantee that the selected
family fits the available space. Commit errors include the affected element IDs.

Same-plane routing is preferred over elevation detours. Within that constraint,
preferred bend classes are 90, 45, 60, 30, 15, 75, 10, 20, 40, 50, 70, 80 degrees,
then irregular angles; length breaks ties. Existing clash checks remain active.

## Fixed source axes (plan-diagonal correction)

The command now stores one horizontal routing frame from the source duct and uses
it for every waypoint and fitting-clearance retry. Incoming segment direction still
validates elbow angles, but it no longer rotates the route's reference axes.
Axis-aligned routes rank ahead of diagonal routes. Two-, three- and four-segment
orthogonal candidates provide room when a simple L has a very short leg or the
destination is behind the incoming direction. Requested points are not moved.
This source-axis preference precedes the plane/angle/length comparison above.

A rotated source intentionally gives a rotated orthogonal frame. A destination
connector with a different horizontal direction may still require a diagonal
approach; nonorthogonal fallback remains available when no feasible orthogonal
candidate survives the direction, fitting-length and clash constraints. Actual
Revit fitting creation and the reported model case still require manual testing.

## Selection details and limits

PickPoint returns coordinates, not an element reference. The command intersects
the pick's view projection with visible host-model terminal meshes. Overlap and
symbolic-only/bounding-box-only hits require explicit native terminal selection.
Linked-model terminals are not editable targets. Use a plan or orthographic 3D view
looking down on the horizontal plane; perspective and edge-on views are rejected.
The temporary work plane is rolled back and connectors are reacquired before creation.

## Verification

- Build against Revit 2023/.NET Framework 4.8.
- Run `pwsh -NoProfile -File tests/Test-RouteGeometry.ps1` from the project directory.
- Geometry tests do not exercise interactive picking or Revit fitting creation.
- The older MCP test report predates this flow; it does not certify these changes.

Manual acceptance cases:

- Rectangular source, 3 points, Esc: rectangular rigid route, no options dialogs.
- Round source, 3 points, Esc: round rigid route, no options dialogs.
- Esc before the first point: no new elements or source extension.
- Terminal click: exactly one rigid/Flex dialog, followed by creation.
- Matching round/rectangular source and terminal: rigid duct → Flex, no extra duct
  and no explicit transition. Check created element categories and connections.
- Different profile or size: rigid duct → transition → Flex; no short round/rectangular
  duct between transition and Flex. Missing transition family must roll back.
- Rectangular terminal: rectangular Flex when available; otherwise Flex disabled.
- Overlapping terminal projections: explicit target selection, no guessed target.
- Same-level waypoints: no slope; angle priority beats a shorter irregular diagonal.
- Missing fitting or failed clash verification: complete rollback, including source extension.
- Tight consecutive elbows: either a valid retry with unchanged waypoints or a clear
  failure; no reversed/zero-length duct and no leftovers from failed attempts.
