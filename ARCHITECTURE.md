# Kalyan Scooty Rush — Technical Architecture & Engineering Spec

## 1. Project Identity & Core Loop
- **Engine:** Unity 6 (URP 3D, Forward Renderer)
- **Primary Target:** WebGL 2 (Desktop & Mobile Browsers) — locked 60 FPS target, zero frame hitches.
- **Starter Circuit:** **Kalyan West Loop** (~3.0 km closed circuit)
  1. **Sector 1 (Launch):** Durgadi Circle -> Lal Chowki -> Sahajanand Chowk (Wide 14m, fast sweeping curves, light traffic)
  2. **Sector 2 (The Squeeze):** Shivaji Maharaj Chowk -> APMC Market (Narrow 9m, tight 60–90 deg turns, dense slow traffic)
  3. **Sector 3 (Climb & Flyover):** APMC Market -> Elevated Flyover (14m wide, 7–9m elevation, gentle <10 deg ramp, high-speed overtakes)
  4. **Sector 4 (The Drop):** Flyover Descent -> Durgadi Circle Start/Finish Arch (Downhill sprint, banked final bend)
- **Rollout Strategy:** Single-player (vs. AI Rivals + Moving Traffic) through Phases 1–4; Multiplayer (WebSockets via Photon Fusion 2 Shared Mode with 4-digit private rooms) plugged into Phase 5 **without rewriting simulation logic**.

---

## 2. Non-Negotiable WebGL Performance Budgets
Every system merged into `main` must pass these hard ceilings in a WebGL release build:

| Metric | Hard Ceiling | Notes |
| :--- | :--- | :--- |
| **Frame Rate** | Browser VSync (`Application.targetFrameRate = -1`) | Never cap manually; let `requestAnimationFrame` pace frames. |
| **GC Allocations (Gameplay)** | **0 B/frame** (hard cap < 1 KB/frame) | Zero allocations inside `FixedTick` and `Tick`. |
| **Draw Calls (SetPass/Batches)** | **< 80 batches** on screen | Static Batching for buildings; GPU Instancing for props/traffic. |
| **Visible Triangles** | **< 100,000 tris** | Low-poly stylized/cel-shaded art direction; single shared atlas per city module set. |
| **Initial WebGL Download** | **< 25 MB (Brotli)** | Minimal Boot/Garage scene; stream Kalyan track via Addressables if needed. |
| **Active Physics Rigidbodies** | **<= 8 total** (Racers only) | Traffic vehicles NEVER use Rigidbodies or WheelColliders. |
| **Active Traffic Vehicles** | **12–18 pooled instances** | Recycled dynamically within a [-60m, +250m] window around the player. |

---

## 3. Folder Structure & Assembly Definitions (`.asmdef`)
Enforce strict dependency direction using Assembly Definitions so presentation, UI, or networking never leak into simulation code.

```text
Assets/
├── _Project/
│   ├── Art/
│   │   ├── Atlases/              # Shared texture atlases (Buildings, Road, Signage)
│   │   ├── Materials/            # URP Stylized / Cel-Shaded materials (GPU Instancing ON)
│   │   ├── Models/
│   │   │   ├── Scooties/
│   │   │   ├── Traffic/          # Auto, KDMT Bus, Tempo, Delivery Van, Car
│   │   │   └── KalyanLandmarks/  # Durgadi Fort, Shivaji Chowk, APMC Gate, Flyover Piers
│   │   └── Shaders/
│   ├── Audio/
│   ├── Configs/                  # ScriptableObjects (ScootyStatsSO, TrackConfigSO, TrafficConfigSO)
│   ├── Prefabs/
│   │   ├── Core/                 # Boot, SimulationManager, InputProviders
│   │   ├── Racers/               # Scooty_Base + visual variants
│   │   ├── Traffic/              # Pooled traffic prefabs with dual BoxColliders
│   │   └── Track/                # Modular buildings, barriers, checkpoints, pickups
│   ├── Scenes/
│   │   ├── 00_Boot.unity         # Lightweight loader + WebGL audio unlock
│   │   ├── 01_GarageLobby.unity  # Scooty selection, upgrades, single/multiplayer room UI
│   │   └── 02_KalyanLoop.unity   # Durgadi -> Shivaji Chowk -> APMC -> Flyover circuit
│   └── Scripts/
│       ├── Core/                 # KalyanRush.Core.asmdef (No dependencies)
│       ├── Simulation/           # KalyanRush.Simulation.asmdef (Refs: Core, Unity.Splines)
│       ├── Presentation/         # KalyanRush.Presentation.asmdef (Refs: Core, Simulation)
│       ├── Networking/           # KalyanRush.Networking.asmdef (Phase 5: Refs: Core, Simulation, Fusion)
│       └── Editor/               # KalyanRush.Editor.asmdef (Editor-only MCP & track tools)
```

**Dependency Rule:**
`Core` <- `Simulation` <- `Presentation`
`Core` <- `Simulation` <- `Networking`
*`Simulation` MUST NEVER reference `Presentation` (UI, Audio, ParticleSystem, Cinemachine) or `Networking`.*

---

## 4. Core Architecture Patterns

### 4.1 Centralized Tick Loop (No Scattered `Update()`)
MonoBehaviour `Update()` invocations carry C++-to-WASM interop overhead in WebGL.
- Only **one** `SimulationRunner` MonoBehaviour exists per race scene.
- All gameplay systems implement `IFixedTickable` or `ITickable` and register with `SimulationRunner`.
- `SimulationRunner` iterates over pre-allocated arrays/lists (`for` loop by index, zero allocations).

### 4.2 Decoupled Scooty Architecture (Multiplayer-Ready)
Every racer (Local Player, AI Rival, or Remote Network Player) uses the exact same simulation core split into 3 layers:

1. **`IScootyInput` (Input Layer — `Core`)**
   ```csharp
   public struct ScootyInputState
   {
       public float Throttle;    // -1 to 1
       public float Steer;       // -1 to 1
       public bool IsDrifting;
       public bool BoostPressed;
   }

   public interface IScootyInput
   {
       ScootyInputState SampleInput();
   }
   ```
   - `LocalScootyInput`: Reads Unity Input System (Keyboard / Touch / Gamepad).
   - `AIScootyInput`: Samples the baked track spline + lookahead obstacle raycasts + subtle rubber-banding.
   - `RemoteScootyInput` (Phase 5): Fed from Photon Fusion network input/snapshot buffer.

2. **`ScootyMotor` (Simulation Layer — `Simulation`)**
   - **NO `WheelCollider`.** Uses a single `Rigidbody` (constrained rotation) + **2-point raycast suspension** (front/rear `Physics.RaycastNonAlloc`) against the `TrackRoad` layer.
   - Driven purely by `ScootyStatsSO` (`MaxSpeed`, `AccelerationCurve`, `TurnRate`, `DriftSlipFactor`, `BoostMultiplier`, `BoostFillRate`).
   - Exposes read-only telemetry struct (`ScootyTelemetry`: `SpeedKmh`, `NormalizedSpeed`, `LeanAngle`, `IsDrifting`, `BoostAmount`, `CrashState`, `IsGhosted`) for the view layer.
   - Handles **Two-Tier Crash Response**:
     - *Tier 1 (Side Scrape, impact angle < 25 deg):* Lateral bounce impulse, 15–20% speed drop, zero stop.
     - *Tier 2 (Hard Crash, direct rear/front hit):* 65% speed drop, lateral nudge toward nearest open lane clearance, **1.5s ghosted invulnerability** (switches physics layer from `Scooty` to `ScootyGhosted` which ignores `TrafficSolid`).

3. **`ScootyView` (Presentation Layer — `Presentation`)**
   - Reads `ScootyTelemetry` in `Tick()` and listens to pure C# events (`OnNearMiss`, `OnScrape`, `OnHardCrash`, `OnBoostStart`).
   - Drives rider/chassis roll lean, handlebar yaw, wheel mesh rotation, pooled skidmark ribbons, CVT engine audio pitch, FOV kick, and ghost-blink shader parameter.

### 4.3 Time-Deterministic Spline Traffic System
To keep WebGL CPU flat AND avoid syncing 20 traffic vehicles over WebSockets in multiplayer, traffic position is a pure mathematical function of match time.

- **Pre-Baked Spline LUT (`BakedSplineAsset` — `ScriptableObject`):**
  - Instead of calling `SplineUtility.Evaluate` live every frame in WASM, an Editor tool bakes each lane spline (Slow Left, Fast Middle, Optional Oncoming) at **1.0m intervals** into flat `Vector3[] Positions` and `Vector3[] Tangents` arrays.
  - Runtime lookup is an O(1) array index + `Vector3.Lerp` (**zero GC, sub-0.05ms for 20 cars**).
- **Deterministic Position Formula:**
  ```text
  distance(t) = (initialOffset + laneSpeed * matchTimeSeconds) % splineTotalLength
  ```
  - In Single-Player: `matchTimeSeconds` starts at 0 on "GO!".
  - In Multiplayer (Phase 5): Host shares `{ int trafficSeed; double raceStartServerTime; }` once at race start. Every browser computes identical vehicle coordinates locally with **zero per-frame traffic packets**.
- **Proximity Object Pool:**
  - `TrafficManager` tracks logical traffic slots (e.g., 45 virtual vehicles distributed around the 3 km loop).
  - Only slots within `-60m` to `+250m` of the local camera along the track spline are assigned a pooled visual prefab (`Auto`, `KDMT_Bus`, `Tempo`, `Van`, `Car`).
  - Moving outside the window returns the prefab to `ObjectPool<TrafficVehicleView>`.
- **Dual-Collider Setup on Traffic Prefabs (Zero MeshColliders):**
  - Child 1 (`Layer: TrafficSolid`): `BoxCollider` scaled to **85% visual width** (forgiving arcade hitboxes for APMC narrow lanes).
  - Child 2 (`Layer: TrafficNearMiss`, `IsTrigger = true`): `BoxCollider` extended **+1.2m left & right**. Entering at >60% top speed without hitting `TrafficSolid` fires `OnNearMiss` (+15% Boost + combo counter).

### 4.4 Track, Checkpoints & Race Flow
- **Checkpoints:** 12–16 ordered `BoxCollider` trigger gates auto-placed along the master spline, grouped into the 4 Kalyan sectors (`Durgadi`, `ShivajiChowk`, `APMC`, `Flyover`).
- **Lap Validation:** Racers must hit checkpoints sequentially (prevents reverse-lap exploits). Wrong-way detection compares `Vector3.Dot(scootyForward, currentSplineTangent) < -0.35f` for > 1.2s.
- **Race State Machine:** `Lobby -> GridCountdown (3-2-1) -> Racing -> Finished -> Podium`.

### 4.5 Physics Layer Collision Matrix
Configure in `Project Settings -> Physics` (unlisted pairs = disabled):
- `Scooty` collides with: `TrackRoad`, `TrackWall`, `TrafficSolid`, `TrafficNearMiss`, `Checkpoint`, `Pickup`, `Scooty`.
- `ScootyGhosted` collides with: `TrackRoad`, `TrackWall`, `Checkpoint` (passes safely through `TrafficSolid` and other `Scooty` during 1.5s crash recovery).
- `TrafficSolid` & `TrafficNearMiss` collide ONLY with `Scooty`.

### 4.6 Three-Mode Input System (Touch, Keyboard, Gamepad)
All three input modes feed the exact same `ScootyInputState` struct via `LocalScootyInput : IScootyInput` so `ScootyMotor` never knows or cares what device the player is using.

| Input Mode | Activation Rule | Control Mapping |
| :--- | :--- | :--- |
| **Keyboard (WASD / Arrows)** | Auto-active on desktop; hot-switches on any key press | `W/Up` Accelerate, `S/Down` Brake/Reverse, `A/D` or `Left/Right` Steer, `Space` Drift, `Left Shift` Nitro, `Esc` Pause |
| **Controller / Gamepad** | Auto-active via Unity Input System (Web Gamepad API); hot-switches on stick/button press | `Left Stick` Steer, `RT` Accelerate, `LT` Brake, `A / Cross` Drift, `B / RB` Nitro, `Start` Pause |
| **Mobile Touch (Landscape Only)** | Auto-enabled when browser reports coarse pointer / touch device (also selectable in Settings) | **Left Thumb:** Left / Right Steer buttons (large split hitboxes). **Right Thumb:** Drift (primary thumb button), Nitro (above Drift), Brake/Reverse + optional Gas pedal (with **Auto-Accelerate ON by default** for mobile, toggleable in Settings). |

#### Zero-GC Touch Input Implementation
- **NEVER use `UnityEngine.UI.Button.onClick` for held driving controls** and **NEVER use legacy `Input.GetKey` or `OnGUI`**.
- Create a lightweight `TouchControlButton` MonoBehaviour implementing `IPointerDownHandler`, `IPointerUpHandler`, and `IPointerExitHandler`.
- Each button writes directly to a pre-allocated `TouchInputBuffer` struct (`SteerLeftHeld`, `SteerRightHeld`, `BrakeHeld`, `DriftHeld`, `BoostHeld`).
- `LocalScootyInput.SampleInput()` reads `TouchInputBuffer` + cached Unity `InputAction` values with **0 B/frame allocation**.
- **Multi-touch rule:** Support simultaneous left-thumb steering + right-thumb drift/nitro holds (`Input.multiTouchEnabled = true`).

---
---

## 5. Strict Zero-GC C# Coding Standards
1. **NO LINQ (`System.Linq`)** anywhere inside `Simulation` or `Presentation` runtime paths.
2. **NO `Instantiate` / `Destroy`** during an active race. Pre-warm all pools (`Traffic`, `SparksVFX`, `BoostPickups`, `FloatingText`) during scene load.
3. **NO `GameObject.Find`, `FindObjectOfType`, or `Camera.main`** inside loops or callbacks. Inject dependencies via Inspector references or a lightweight `RaceContext` initializer.
4. **NO physics allocations:** Use `Physics.RaycastNonAlloc`, `Physics.SphereCastNonAlloc`, and `Physics.OverlapBoxNonAlloc` with pre-allocated static/field buffers.
5. **NO per-frame string allocations:** Use pre-formatted lookup tables for speedometer integers (`"000"`–`"199"`) or `TextMeshPro.SetText("{0:0}", speed)` (TMP's zero-alloc overload).
6. **NO closures or lambda allocations** inside `Tick` / `FixedTick`. Use cached delegates or direct method groups initialized in `Awake`.
7. **NO `UnityEvent` in hot paths:** Use plain C# `event Action<T>` for gameplay events.
8. **NO `MeshCollider` on dynamic objects or decorative buildings:** Use primitive `BoxCollider` walls extruded along spline edges for track boundaries.
9. **Struct-first data flow:** Pass input and telemetry via `readonly struct` or `in` parameters to avoid heap boxing.

---

## 6. Multiplayer Integration Seam (Phase 5 Blueprint)
Do NOT install networking SDKs until Phases 1–4 pass WebGL profiling. Keep these seams clean so Phase 5 takes days, not weeks:
- **Transport:** WebSockets Secure (`WSS`) via **Photon Fusion 2 (Shared Mode)** — native WebGL support, cloud room codes (4-digit PIN), automatic host migration if a player closes their tab.
- **What Syncs Over Network:**
  - Room metadata (PIN, Lap Count, Weather/TimeOfDay, `trafficSeed`, `raceStartTime`).
  - Per-racer: `Position`, `Rotation`, `Speed`, `LeanAngle`, `IsDrifting`, `IsBoosting`, `CurrentCheckpoint`, `LapIndex` (interpolated via `NetworkTransform` / custom snapshot buffer).
- **What NEVER Syncs Over Network:**
  - Moving traffic vehicles (computed locally via deterministic formula).
  - Skidmarks, sparks, near-miss whoosh SFX, camera FOV (derived locally from telemetry).
  
  ## 7. Web Website, Mobile Browser & Strict Landscape Spec

### 7.1 Strict Landscape Enforcement (No Portrait Gameplay)
Because mobile browsers ignore Unity's native orientation lock outside fullscreen (and iOS Safari lacks Screen Orientation Lock API support), enforce landscape in **two layers**:

1. **Custom WebGL Template (`Assets/WebGLTemplates/KalyanRushWeb/index.html`)**
   - Include a full-screen CSS orientation blocker triggered by `@media (orientation: portrait)` on touch devices:
     - Displays a clean full-screen overlay: *"Rotate your phone to Landscape to race in Kalyan"*.
     - Hides/blocks pointer events to the WebGL canvas while in portrait.
     - Calls `unityInstance.SendMessage("WebBridge", "OnOrientationChanged", "portrait")` (and `"landscape"` on rotate back) so Unity immediately **auto-pauses the race & mutes audio** in portrait instead of letting the player crash into APMC traffic while rotating their phone.
   - **Fullscreen + Lock on First Tap (Android Chrome / Edge):** When the user taps **"PLAY"** on the boot overlay:
     1. Unlock WebAudio context (mandatory for browser audio).
     2. Request `document.documentElement.requestFullscreen()` and `screen.orientation.lock("landscape")` inside a `try/catch` (fails silently on iOS Safari, where the CSS overlay seamlessly enforces landscape).

2. **Browser Touch Hygiene (Mandatory CSS in `index.html`)**
   ```css
   html, body, #unity-canvas {
     margin: 0;
     padding: 0;
     width: 100%;
     height: 100%;
     overflow: hidden;
     touch-action: none;           /* Blocks scroll, pinch-zoom, pull-to-refresh */
     user-select: none;            /* Blocks accidental text highlight */
     -webkit-user-select: none;
     -webkit-touch-callout: none;  /* Blocks iOS long-press menu on steering buttons */
     background: #0d0f14;
   }
   ```

### 7.2 Mobile WebGL Anti-Lag & UI Rules
- **Cap Device Pixel Ratio (CRITICAL for 60 FPS on phones):** Modern phones run at 2.5x–3x DPR, which renders 6x–9x more pixels than necessary and tanks mobile GPU frame rates. In `index.html`:
  ```js
  const isMobile = /Android|iPhone|iPad|iPod/i.test(navigator.userAgent);
  config.devicePixelRatio = isMobile
    ? Math.min(window.devicePixelRatio || 1, 1.5)
    : Math.min(window.devicePixelRatio || 1, 2.0);
  ```
- **Safe Area Support:** Anchor all Touch HUD buttons inside a `SafeAreaFitter` container reading `Screen.safeArea` so camera punch-holes and gesture bars never overlap the Steer or Nitro buttons.
- **Responsive Canvas Scaling:** Use `CanvasScaler` set to `Scale With Screen Size`, Reference Resolution `1920 x 1080`, `Match = 0.5` (balanced width/height) so wide 20:9 mobile screens and 16:9 desktops both keep HUD controls clean and reachable.
- **Mobile Quality Tier:** `WebBridge` detects mobile on boot and applies a lightweight URP quality preset (shadows reduced/disabled on traffic, lower particle emission count) automatically while keeping 60 FPS locked.