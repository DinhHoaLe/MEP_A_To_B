# Live Revit MCP test results — 2026-12-14

Environment: Revit 2023 (23.0.11.19), active model new.rvt, pyRevit IronPython 2.7. Tests load current DLL bytes and invoke production methods through reflection. Interactive Execute/PickPoint dialogs are not invoked.

All mutations were dry runs or enclosed in rolled-back transactions/groups. Original connector positions/connections on elements 924304, 924343, 925971 were checked after the tests and matched the baseline. No save was performed.

## Results

| Case | Outcome | Evidence/run |
|---|---|---|
| Straight source extension | PASS creation | 1f0b27d88c1b |
| Perpendicular elbow | PASS creation | 1f0b27d88c1b |
| Horizontal then vertical drop | PASS creation | 1f0b27d88c1b |
| Forward/lateral right-angle route | PASS creation | 1f0b27d88c1b |
| Rectangular terminal, rigid | PASS connections without obstacles | fa14bb66599a |
| Round terminal, rigid + transition | PASS connections without obstacles | fa14bb66599a |
| Rectangular → round duct → flex → round terminal | PASS connections without obstacles | fa14bb66599a |
| Waypoint route then terminal flex | PASS connections without obstacles | fa14bb66599a |
| Temporary work plane commit, rollback, connector ID reacquisition | PASS | fa14bb66599a |
| Read host + linked collision data | PASS, 242 obstacle boxes | b3a6ce6a45a4 |
| Four terminal cases with original collision model | FAIL planner: no feasible route | 0de1064ae930 |
| Temporarily move other nearby terminal, rerun same four cases | PASS including clash verification | 2b35d3474fd9 |
| Same isolated four cases, actual transaction commits inside rolled-back groups | PASS, Committed | 84da2ed833ba |
| Elevation detour above beam | FAIL real fitting creation | de7c4d40174b |
| Elevation detour below beam | FAIL real fitting creation | de7c4d40174b |
| Multiple beam detour | FAIL real fitting creation | de7c4d40174b |
| Blocked above/below | Correct rejection by planner | de7c4d40174b |

The detour fixtures use synthetic obstacle boxes and real existing source duct/fitting families. Production lead is computed from source size. These are not physical beam placements.

## Confirmed problems

1. Existing terminal proximity blocks routes under conservative box avoidance. A diagnostic with 1 ft box expansion found terminal 924343's box contains the connector of 925971. Moving the other terminal temporarily made all four routes succeed with actual sizing/clearance and commit. This proves sensitivity to those boxes, not an actual solid intersection between terminal families.
2. Detour fitting creation raises Revit's error: `The duct/pipe has been modified to be in the opposite direction causing the connections to be invalid.` After rollback, continued access produces `The referenced object is not valid...`. Thus work-plane rollback is not the only origin of that message. Exact offending join/required fitting spacing still needs instrumentation; do not assume a fixed spacing increase alone solves it.
3. Geometry-only tests do not cover real fitting trimming/extension and cannot certify these paths.

## Not yet certified

- Interactive multi-point selection, ESC/cancel at every dialog, changing planes through actual UI, and user Undo.
- Missing-family cases, different loaded family/type combinations, rectangular twist and rotated layouts.
- Physical beam placement, transformed link fixture checks, actual openings and self-clash.
- Full command Execute end-to-end (tests exercise its methods, not its dialogs).

Scripts: tests/Revit-TerminalCases.py and tests/Revit-DetourCases.py. Run through pyRevit MCP dry_run=true only; fixture IDs are specific to this model. The terminal script temporarily moves the other terminal and restores via rollback.
