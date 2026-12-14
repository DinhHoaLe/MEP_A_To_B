# Revit 2023 routing checks

Build: `dotnet build MEP_A_to_B.csproj -c Release`.
Geometry tests: `pwsh -NoProfile -File Test-RouteGeometry.ps1`.

Automated tests compile the production `RouteGeometry.cs` against a mathematical XYZ stand-in. They cover shortest length versus angle ranking, equal-length 90-degree preference, rotated layouts, connector approach, horizontal-first routing, waypoint continuity, vertical detours, blocked detours, clearance expansion and terminal flex splitting. They do not execute Revit API geometry, fittings, selection UI, transactions or flex creation.

Load `bin/Release/MEP_A_to_B.dll` with Add-in Manager (Manual), then run `MEP_A_to_B.DuctRouteCommand`. Reload the rebuilt DLL before testing.

## Manual acceptance checks (require Revit)

1. Free duct end to lower diffuser, rigid: travel horizontally, then drop near B. Inspect in section; all new rigid segments remain horizontal/vertical.
2. Forward/lateral point: shorter diagonal wins over a longer 90-degree route. Rotate the arrangement in plan and repeat. Families must support the selected bend angle.
3. Point directly forward: extend the original duct, retaining its element ID. A perpendicular target starts at an elbow without a mandatory source stub.
4. Equal-length alternatives: prefer 90-degree bends, then other preferred angles, then fewer vertices.
5. Different-size connectors: transition connects at B. Rectangular twist or unavailable families must fail with the original source restored.
6. Terminal flex and a compatible loaded Flex Duct Type: upstream route stays rigid and only the final leg uses flex; both flex connectors connect. Check round/rectangular profiles and a transition between different profiles. Inspect actual flex shape and length.
7. No loaded Flex Duct Type: the options dialog prevents proceeding with flex. A type whose profile differs from B is rejected before creation. Flex requires a connector destination.
8. Multiple points: press ESC, change work plane, select more points, press ESC and finish at a point (rigid) or connector. Inspect passage through every point and all joins.
9. Cancel work-plane/point/connector selection or confirmation: no new duct and no permanent temporary work plane. On success, the original work plane is also restored. Undo once restores the source and removes the complete route.
10. Beam across route: automatically pass above or below with the configured gap. Add a floor below: upper alternative wins. Add a ceiling above: fail if neither path fits within the offset limit.
11. Several beams: all detour segments, including risers, avoid every obstacle. Increasing duct size or clearance changes the detour. Thin obstacles still permit sufficiently long vertical segments for fittings.
12. Move/rotate a Revit link containing a beam: use transformed world bounds. Unloaded links are reported in confirmation and cannot be checked.
13. Vertical drop blocked by a floor: reject when no candidate drop works; change waypoints. Bounding-box avoidance does not identify openings inside the box.
14. Fitting/flex curves into a protected obstacle box after regeneration: reject and roll back. Increase clearance or change guide points before retrying.
15. Missing fitting family or transaction error: failure with details, no partial route.
16. A pre-existing source clash away from its free end must not fail solely because of the unchanged portion: validate the new extension.

## Known bounds

- Shortest among generated candidates; Dijkstra is shortest on each bounded elevation graph, not a complete 3D optimizer.
- Waypoint legs are solved sequentially. Poor waypoint placement can make a later leg infeasible.
- Endpoint/waypoint positions stay fixed. A vertical leg cannot evade an obstacle by vertical translation.
- Conservative world-axis bounding boxes may overestimate obstacles. Openings, mesh-only objects, linked CAD and self-clash among newly created route elements are not resolved.
- Endpoint owners A/B and their insulation/lining are excluded for attachment.
- Flex curves can leave their polyline guide. Post-creation checks reject residual clashes; no automatic retry after fitting/flex geometry failure.
- Actual fitting support, flex shape and transaction behavior still require manual Revit checks.
