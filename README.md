# VR Cricket Simulator, Temporal Occlusion & Eye-Tracking Research Lab

A **Unity 6 (`6000.6.6f1`) + URP + OpenXR** Virtual Reality Cricket Simulator built for **Meta Quest 3S / PCVR / Vive Pro Eye / Quest Pro** (with full **XR Interaction Simulator** desktop fallback), featuring a Wankhede-style Day/Night international stadium, realistic cricket ball aerodynamics, two-handed V-grip batting, adaptive AI bowling & 11-player fielding, MCC 5-step LBW officiating, zero-impact broadcast/highlight cameras, a **Temporal Occlusion Visual Anticipation Training Lab** (*Müller et al., 2024*), and a **VR Eye-Tracking & Spatial Validation Lab** (*Schuetz & Fiehler, 2022*).

---

## Key Features

### 1. Wankhede-Style Day & Night International Stadium
- **Procedural Stadium & Lighting ([`StadiumBuilder.cs`](Assets/Scripts/Environment/StadiumBuilder.cs)):**
  - 10 mowed turf rings, 3 parallel clay pitches, 30-yard inner circle, white boundary rope, LED perimeter boards, curved louver concrete facade, cantilever steel truss roof, bowler's-end glass pavilion, matte-black sight screens, and live 3D Jumbotrons.
  - **Day / Night Match Toggle (`[N]` or Jumbotron button):** Switches between crystal-clear Daytime sky (`Red Test Leather Ball`) and Deep Night Match mode (`White ODI/T20 Ball`) with 4 corner floodlight towers, glowing `6×4` HDR LED panels, additive volumetric light beam cones, Global Volume Bloom, and zero fog.
- **Modular Concrete Bleachers & Animated Crowd ([`ModularBleacherBuilder.cs`](Assets/Scripts/Environment/ModularBleacherBuilder.cs), [`ModularCrowdBuilder.cs`](Assets/Scripts/Environment/ModularCrowdBuilder.cs), [`CrowdAudioManager.cs`](Assets/Scripts/Gameplay/CrowdAudioManager.cs)):**
  - `10,500+` GPU-instanced glossy royal-blue bucket seats with tempered glass guardrails, `~87%` seated LOD crowd with standing ovations on boundaries/wickets, and match-reactive crowd audio (ambient murmur, run-up claps, near-miss gasps, boundary roars + DJ airhorn, wicket roars).
- **Destructible Stumps ([`StumpsController.cs`](Assets/Scripts/Gameplay/StumpsController.cs)):** Physics-enabled stumps & bails that scatter on impact and auto-reset.

### 2. VR Batsman Avatar, Crease Lock & Two-Handed English Willow Bat
- **OpenXR & Eye Gaze Auto-Config ([`VRCricketXRAutoConfig.cs`](Assets/Scripts/Editor/VRCricketXRAutoConfig.cs)):** Auto-configures `OpenXRLoader`, 7 controller interaction profiles, `EyeGazeInteraction` (`XR_EXT_eye_gaze_interaction`), `USE_INPUT_SYSTEM_POSE_CONTROL`, `USE_STICK_CONTROL_THUMBSTICKS`, and `InteractionLayer 31 = Teleport`.
- **First-Person VR Batsman Avatar ([`VRBatsmanAvatarController.cs`](Assets/Scripts/XR/VRBatsmanAvatarController.cs), [`VRCricketPlayerRig.cs`](Assets/Scripts/XR/VRCricketPlayerRig.cs)):**
  - Auto-height calibration (`5 ft – 6.5 ft`), Teal/White & Red/White kits (`[K]` toggle), ribbed leg pads (`BatsmanPad`), spiked shoes, animated VR controller batting gloves, and 1:1 room-scale XZ tracking with step-out crease detection (`isFrontFootOutOfCrease`).
  - **Unobstructed Downward Vision:** Helmet, upper chest/collar, shoulders, and short sleeves are culled via `PlayerHead` Layer 14 from the VR Main Camera (`nearClipPlane = 0.15m`) with slimmed backward-offset torso alignment so the bat, gloves, and pitch are always clear when looking down.
- **Sculpted English Willow Bat & Physics Tracking ([`CricketBatVisualBuilder.cs`](Assets/Scripts/XR/CricketBatVisualBuilder.cs), [`TwoHandedVRBat.cs`](Assets/Scripts/XR/TwoHandedVRBat.cs), [`PhysicsBasedVRBatTracker.cs`](Assets/Scripts/XR/PhysicsBasedVRBatTracker.cs)):**
  - `VelocityTracking` (`1.25 kg`), automatic top-to-bottom hand ordering, swept continuous hit detection ([`BatCollision.cs`](Assets/Scripts/XR/BatCollision.cs), [`BatSwingInstance.cs`](Assets/Scripts/XR/BatSwingInstance.cs)), sweet-spot vs edge audio-haptic feedback ([`BatImpactHapticFeedback.cs`](Assets/Scripts/XR/BatImpactHapticFeedback.cs), [`HeavyBallImpactFeel.cs`](Assets/Scripts/XR/HeavyBallImpactFeel.cs)).

### 3. Adaptive AI Bowler, MS Dhoni Wicket Keeper & 9 Dynamic Fielders
- **AI Bowler & Wicket-to-Offside Corridor ([`BowlerAIAgent.cs`](Assets/Scripts/Gameplay/BowlerAIAgent.cs), [`BowlerController.cs`](Assets/Scripts/Gameplay/BowlerController.cs), [`BallSpawner.cs`](Assets/Scripts/Gameplay/BallSpawner.cs), [`BallPhysics.cs`](Assets/Scripts/Physics/BallPhysics.cs)):**
  - Fast (`RightArmFast`, `140 km/h`) and Spin (`LeftArmSpin`, `88 km/h`) modes with Bumrah-inspired 4-phase action, dynamic seam/Magnus aerodynamics, and realistic wicket-to-offside line corridor.
- **3D MS Dhoni Style Wicket Keeper ([`MSDhoniKeeperBuilder.cs`](Assets/Scripts/Gameplay/MSDhoniKeeperBuilder.cs), [`WicketKeeperController.cs`](Assets/Scripts/Gameplay/WicketKeeperController.cs), [`WicketKeeperModelImporter.cs`](Assets/Scripts/Editor/WicketKeeperModelImporter.cs)):**
  - Sculpted anatomical keeper (plus optional `.fbx`/`.glb` Humanoid drop-in in `Assets/Models/WicketKeeper/`), authentic `BehindStumps` depth (`12–14m` Fast / `1.4m` Spin, `OffSide ±0.35m` RH/LH), 2-bone IK ball tracking, dives, caught-behind, `0.14s` lightning stumpings, run-outs, and high-arc return throw lock (`IsReturningBallToBowler`).
- **9 Distinct Stadium Fielders & Adaptive AI Captain ([`FieldingManager.cs`](Assets/Scripts/Gameplay/FieldingManager.cs), [`FielderAI.cs`](Assets/Scripts/Gameplay/FielderAI.cs), [`FielderVisualBuilder.cs`](Assets/Scripts/Gameplay/FielderVisualBuilder.cs)):**
  - Powerplay / Balanced / Death presets (`[F]`) + VR laser drag-and-drop custom placement.
  - Boundary fielders snapped to `boundaryRadius - 2.5m`; fast jog (`6.2 m/s`) & ball-intercept sprint (`8.2 m/s`); authentic Fast (`14.2m` / `15.2m` diagonal slip arc) & Spin (`2.8m` slip) depths.
  - Adaptive AI Captain reacts to bowler delivery plans, 8-zone wagon-wheel boundary history, spin step-outs, 3-dot-ball ring squeezes, and RH/LH switches.
  - **MCC Bowling Lock (`AreAllFieldersSet()`):** Bowler waits until all 9 fielders and keeper are settled before starting run-up.

### 4. MCC 5-Step LBW Engine & Zero-Impact Broadcast / Highlight Cameras
- **Authentic 5-Step MCC LBW Engine ([`LBWSystem.cs`](Assets/Scripts/Gameplay/LBWSystem.cs), [`CricketLBWManager.cs`](Assets/Scripts/Gameplay/CricketLBWManager.cs)):**
  - Evaluates Bat-first exclusion, Pitching zone, Impact zone, ballistic Wicket-hitting prediction, and No-Ball/Free-Hit rules with hollow padded-foam thud SFX, VR controller haptics, `"HOWZAT!"` appeal, and Hawkeye 3-bar banner.
- **Broadcast Camera Rig & Async Wicket Highlight Recorder ([`BroadcastCameraRig.cs`](Assets/Scripts/Gameplay/BroadcastCameraRig.cs), [`WicketHighlightRecorder.cs`](Assets/Scripts/Gameplay/WicketHighlightRecorder.cs)):**
  - **100% Zero Impact on Main VR Camera** (`Stereo Target Eye = Both` untouched).
  - Off-screen `30 FPS` `RenderTexture` cameras: `BroadcastOverviewCam` (Pitch / Stadium Drone / Side Stump views via **`[C]`** on desktop), `BallTrackerCam` (auto-tracks bat hits with dynamic zoom), and `HighlightSidePitchCam` (`6s` `AsyncGPUReadback` rolling buffer + `2s` post-wicket capture saved asynchronously to `persistentDataPath/Highlights/` + `0.5x` slow-motion Instant Replay on the Jumbotron).

### 5. Temporal Occlusion Training Lab (Müller et al., 2024)
- **Occlusion & Replay ([`TemporalOcclusionManager.cs`](Assets/Scripts/Gameplay/TemporalOcclusionManager.cs), [`TemporalOcclusionTrainingUI.cs`](Assets/Scripts/XR/TemporalOcclusionTrainingUI.cs)):**
  - Toggleable via **`[O]`** (hidden by default behind crease sightline).
  - Supports `PreReleaseMinus80ms`, `AtRelease0ms`, `PostRelease80ms`, `PostRelease160ms`, and `PreBounce` occlusion windows, Perception-Only & Perception-Action modes, Point-Light Display, Above-Real-Time Speed (`1.25x`), Pressure Mode, and CSV export.

### 6. VR Eye-Tracking & Spatial Validation Lab (Schuetz & Fiehler, 2022)
- **OpenXR Eye Gaze & Fallback Provider ([`VREyeTrackingManager.cs`](Assets/Scripts/EyeTracking/VREyeTrackingManager.cs)):**
  - Reads **OpenXR `XR_EXT_eye_gaze_interaction` (`<EyeGaze>/pose`)** and binocular **`XR EyesData`** (Left, Right, and Combined/Cyclopean gaze origins, directions, and eye openness) on Vive Pro Eye / Quest Pro, with automatic **Head-Gaze Fallback** on Quest 3S / Desktop.
  - Includes **Pupil-Based IPD Estimation (`mm`)**, **Vision Correction tagging** (`Uncorrected` / `Glasses` / `ContactLenses`), **Foveated Rendering** (`XRDisplaySubsystem.foveatedRenderingLevel` + `GazeAllowed`), and **Gaze-Based UI Dwell Selection** with `3.5°` minimum target angular size check.
- **5-Point Calibration & 74-Target Spatial Validation ([`EyeTrackingValidationSuite.cs`](Assets/Scripts/EyeTracking/EyeTrackingValidationSuite.cs)):**
  - **5-Point Calibration (`[F5]`):** Head-locked 5-point offset calibration with multi-session `calibration_reliability.csv` logging.
  - **74-Target Protocol (`[F6]`)** + **Quick 12-Target Demo (`[F7]`):** `37` Far (`6.0m`, `±15°`) + `37` Near (`0.5m`, `±10°`) targets on a constant medium-gray (`#808080`) pupil-control backdrop (`0.1°` black dot on `0.5°` white disc, `2.0s` fixation with `0.5s` saccade skip, `0.2s` green confirmation, `1.0s` ISI).
  - **Holmqvist Quality Metrics & FOV Heatmap:** Computes Spatial Accuracy (`°`), Precision SD (`°`), Inter-Sample RMS (`°`), Data Loss `%`, Repeated Samples `%`, outlier exclusion (`>= 5.0°` or `> 90%` repeated), Central vs Peripheral / Upper vs Lower FOV breakdown, and exports summary/raw CSVs + `fov_error_heatmap_*.png` to `Application.persistentDataPath/EyeTrackingData/`.
- **Ball Smooth-Pursuit Gaze Tracker & VR Lab UI ([`BallSmoothPursuitGazeTracker.cs`](Assets/Scripts/EyeTracking/BallSmoothPursuitGazeTracker.cs), [`EyeTrackingLabUI.cs`](Assets/Scripts/EyeTracking/EyeTrackingLabUI.cs)):**
  - Automatically tracks gaze error on every bowled ball from release to pre-impact (`last 150ms`), Time-on-Ball `%` (`<= 3.5°`), and peak pursuit angular velocity (`°/s`), exporting `ball_smooth_pursuit_*.csv`.
  - Toggleable VR World-Space Lab Panel via **`[E]`** or the Jumbotron **`EYE LAB [E]`** button.

---

## Controls

| Action | VR (Quest / OpenXR) | PC / Simulator |
| --- | --- | --- |
| Grab Bat (1-Hand / 2-Hand) | Left / Right **Grip** | Click `HOLD BAT [G]` or press **`G`** |
| Swing / Hit Ball | Swing controller(s) naturally | Move mouse / simulator hands |
| Bowl Next Ball | Click `BOWL NEXT [SPACE]` on Jumbotron | **`Space`** or **`B`** |
| Fast / Spin Bowler | Click `FAST BOWLER` / `SPIN BOWLER [S]` | **`S`** |
| Toggle AI Bowler | Click `AI [A]` on Jumbotron | **`A`** |
| Cycle Fielding Preset | Click `FIELDING` on Jumbotron | **`F`** |
| Toggle Day / Night Match | Click `MODE: DAY/NIGHT` on Jumbotron | **`N`** |
| Take Guard / Recenter | Click `TAKE GUARD [R]` on Jumbotron | **`R`** |
| Switch RH / LH Stance | Click `SWITCH RH/LH` on Jumbotron | Click `SWITCH RH/LH` |
| Toggle Batsman Kit Color | — | **`K`** |
| Switch Broadcast Desktop Cam | — | **`C`** |
| Toggle Desktop Monitor Cam | — | **`M`** |
| Toggle Temporal Occlusion Stand | — | **`O`** |
| Toggle Eye-Tracking Lab Panel | Click `EYE LAB [E]` on Jumbotron | **`E`** |
| 5-Pt Eye Calibration / 74-Pt / 12-Pt | Click buttons in Eye Lab Panel | **`F5`** / **`F6`** / **`F7`** |

---

## Tech Stack & Project Structure

- **Unity Version:** `6000.6.6f1`
- **Render Pipeline:** Universal Render Pipeline (`17.6.0`, Forward Rendering for Single-Pass Instanced XR)
- **XR Stack:** `com.unity.xr.openxr` `1.18.0`, `com.unity.xr.management` `4.7.0`, `com.unity.xr.interaction.toolkit` `3.6.1`, `com.unity.inputsystem` `1.20.0`

```text
Assets/
├── Models/WicketKeeper/           # Optional Humanoid .fbx/.glb drop-in folder
├── Prefabs/
│   ├── CricketBall.prefab
│   └── CricketBat.prefab
├── Scenes/
│   └── SampleScene.unity
├── Scripts/
│   ├── Editor/
│   │   ├── VRCricketSceneSetup.cs
│   │   ├── VRCricketXRAutoConfig.cs
│   │   └── WicketKeeperModelImporter.cs
│   ├── Environment/
│   │   ├── ModularBleacherBuilder.cs
│   │   ├── ModularCrowdBuilder.cs
│   │   └── StadiumBuilder.cs
│   ├── EyeTracking/
│   │   ├── BallSmoothPursuitGazeTracker.cs
│   │   ├── EyeTrackingLabUI.cs
│   │   ├── EyeTrackingValidationSuite.cs
│   │   └── VREyeTrackingManager.cs
│   ├── Gameplay/
│   │   ├── BallOutcomeTracker.cs
│   │   ├── BallSpawner.cs
│   │   ├── BowlerAIAgent.cs
│   │   ├── BowlerController.cs
│   │   ├── BowlerVisualBuilder.cs
│   │   ├── BroadcastCameraRig.cs
│   │   ├── CricketGameManager.cs
│   │   ├── CricketLBWManager.cs
│   │   ├── CricketSceneBootstrapper.cs
│   │   ├── CrowdAudioManager.cs
│   │   ├── FielderAI.cs
│   │   ├── FielderVisualBuilder.cs
│   │   ├── FieldingManager.cs
│   │   ├── LBWSystem.cs
│   │   ├── MSDhoniKeeperBuilder.cs
│   │   ├── StumpsController.cs
│   │   ├── TemporalOcclusionManager.cs
│   │   ├── WicketHighlightRecorder.cs
│   │   └── WicketKeeperController.cs
│   ├── Physics/
│   │   └── BallPhysics.cs
│   └── XR/
│       ├── AdjustVRMenuDisplay.cs
│       ├── BatCollision.cs
│       ├── BatImpactHapticFeedback.cs
│       ├── BatSoundImpact.cs
│       ├── BatSwingController.cs
│       ├── BatSwingInstance.cs
│       ├── CricketBatVisualBuilder.cs
│       ├── HeavyBallImpactFeel.cs
│       ├── PhysicsBasedVRBatTracker.cs
│       ├── TemporalOcclusionTrainingUI.cs
│       ├── TwoHandedVRBat.cs
│       ├── VRBatsmanAvatarController.cs
│       ├── VRCricketPlayerRig.cs
│       ├── VRLegPadsController.cs
│       └── VRScoreboardUI.cs
└── Settings/
    ├── PC_Renderer.asset
    └── PC_RPAsset.asset
```

---

## Getting Started

1. Clone the repository and open the folder in **Unity Hub (`6000.6.6f1`)**.
2. Open [`Assets/Scenes/SampleScene.unity`](Assets/Scenes/SampleScene.unity).
3. To test in **VR**, connect your **Meta Quest 3S / Quest Pro / Vive Pro Eye** via OpenXR and press **Play**.
4. To test on **PC without a headset**, disconnect the headset link and press **Play** (`XR Interaction Simulator` activates automatically).
5. Use **`[N]`** for Day/Night mode, **`[C]`** for Desktop Broadcast camera views, **`[E]`** for the Eye-Tracking Research Lab, and **`[O]`** for Temporal Occlusion Training.
Contributed by Kashish Gahelot.