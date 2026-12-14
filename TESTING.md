# Revit 2023: horizontal-first routing

Build: `dotnet build MEP_A_to_B.csproj -c Release`.
Load `bin/Release/MEP_A_to_B.dll` with Add-in Manager (Manual), then run
`MEP_A_to_B.DuctRouteCommand`. Reload the rebuilt DLL before retesting.

## Behavior

- Existing source duct: no mandatory straight stub. Turns use an elbow at its free end.
- Collinear continuation: extend the source duct itself, preserving its element ID.
- Horizontal travel uses model XY, including arbitrary plan angles. Height changes use model Z.
- Prefer horizontal travel at A elevation, then change height near B.
- In the horizontal plane, angle preference is 90, 45, 60, 30, 15, 75,
  10, 20, 40, 50, 70, 80 degrees, then irregular angles. These are bend
  angles relative to the preceding duct, including the source connection.
- Routes are compared by their least-preferred bend classes before length.
  A shorter diagonal cannot displace a feasible all-right-angle route.
  Straight continuation does not require an artificial elbow.
- Geometric fallback considers segment length, endpoint direction and bend limits.
  Actual fitting creation still depends on the project families; a Revit fitting
  failure rolls back the route rather than guaranteeing another family will fit.
- New duct segments must be horizontal or vertical, including after fitting placement.
- A point target uses its picked work-plane elevation.
- A tilted B connector is rejected in no-slope mode; no sloped fallback is created.
- Fittings can trim/extend duct endpoints to fit. They require appropriate loaded families
  and routing preferences. Rectangular twist and insufficient fitting space may fail.
- Changes, including extension of the source, are inside the same transaction and roll back on failure.

## Checks

`pwsh -NoProfile -File Test-RouteGeometry.ps1` tests planner geometry with mathematical
stand-ins, not Revit fitting behavior.

Manual checks in Revit (not executed by the automated geometry test):

1. Existing horizontal duct to lower diffuser: horizontal run at source elevation,
   then vertical drop. Inspect slope in section; no initial straight stub.
2. Rotate this arrangement in plan, for example 30 degrees: same behavior.
3. Point directly ahead on the source centerline: original duct ID is retained and
   length increases; no separate collinear duct appears.
4. Point perpendicular to source: elbow attaches to source; no straight stub.
5. Different destination elevation and horizontal connector: horizontal travel first,
   vertical change near destination, horizontal approach along B direction.
6. Round/rectangular and differing sizes: transition at B, horizontal/vertical centerlines.
7. Missing elbow/transition family: creation fails and original source is restored.
8. Undo a successful route: restore original source length and remove created elements.
9. A forward/lateral point on the same plane: prefer a 90-degree route over a direct diagonal.
10. Same-plane B connector rotated 45 degrees: use 45-degree bends if all-90 is infeasible.
11. Same-plane B connector rotated 37 degrees: allow an irregular bend only after
    preferred-angle candidates fail the geometric constraints.
