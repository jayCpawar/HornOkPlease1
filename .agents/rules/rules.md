# Antigravity & Unity MCP Operating Guardrails

## Rule 0: Read Before Writing
Before creating or editing ANY script, prefab, or scene object, read `ARCHITECTURE.md` in the repository root. Every file must conform to the folder layout, `.asmdef` boundaries, and Section 5 Zero-GC rules.

## Scope Boundaries (AI Autonomous vs. Human Supervisor)
### Allowed via Unity MCP (Autonomous):
- Creating/editing C# scripts inside `Assets/_Project/Scripts/`.
- Creating `ScriptableObject` assets inside `Assets/_Project/Configs/`.
- Creating Unity Editor automation scripts inside `Assets/_Project/Scripts/Editor/` (e.g., Spline-to-LUT baker, Checkpoint auto-placer, Spline wall collider generator).
- Scaffolding UI hierarchy, wiring serialized fields, creating placeholder greybox prefabs, and setting physics layers.

### Requires Explicit User Approval BEFORE Executing:
- Modifying `ProjectSettings` (URP Asset, Graphics, Player/WebGL settings, Input Actions, Physics Layer Matrix).
- Installing or upgrading packages in `Packages/manifest.json`.
- Deleting existing scene objects, prefabs, or overwriting hand-tuned `ScootyStatsSO` / Kalyan road spline geometry.
- Refactoring more than 3 files in a single task.

## Atomic Ticket Protocol
1. Work on **one vertical system per prompt** (e.g., "Build `BakedSplineAsset` + Editor baker" — never "Build traffic, scooty, and UI together").
2. After writing scripts via MCP, **always trigger Unity compilation and check the Unity Console for compiler errors and warnings** before reporting completion.
3. Never leave unused `Update()`, `Start()`, or `using System.Linq;` boilerplate in generated scripts.

## Mandatory Self-Audit Before Marking Any Task Done
Verify and report these 5 checks in your response:
- [ ] **Assembly Check:** Does `Simulation` have zero references to `Presentation`, UI, Audio, or Networking?
- [ ] **Zero-GC Check:** Zero `new`, LINQ, `Instantiate`, string concat, or allocating `Physics.*` calls inside `Tick()` / `FixedTick()`?
- [ ] **Collider Check:** No `WheelCollider` and no `MeshCollider` added to traffic or scooties?
- [ ] **Determinism Check:** Do traffic movements depend strictly on `matchTimeSeconds` and `BakedSplineAsset` (no `UnityEngine.Random` at runtime)?
- [ ] **Compile Check:** Unity Editor Console reports 0 errors after script reload.