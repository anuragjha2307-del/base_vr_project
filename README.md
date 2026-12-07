# VR Cricket Simulator, Temporal Occlusion & Eye-Tracking Research Lab

A **Unity 6 (`6000.6.6f1`) + URP + OpenXR** Virtual Reality Cricket Simulator built for **Meta Quest 3S / PCVR / Vive Pro Eye / Quest Pro** (with full **XR Interaction Simulator** desktop fallback), featuring a Wankhede-style Day/Night international stadium, enclosed 3-Story Pavilion Dressing Room with **Walk-in-Place (WIP)** walk-out, 120 Hz ballistic pitch bounce & target-locked spin physics, two-handed V-grip batting with subtle swing assist, live Hinglish/English commentary & night fireworks, **Match Telemetry CSV Export**, a **Temporal Occlusion Visual Anticipation Training Lab** (*Müller et al., 2024*), and a **VR Eye-Tracking & Spatial Validation Lab** (*Schuetz & Fiehler, 2022*).

---

## Output Previews

| Wankhede-Style Stadium, Outfield & Fielding | Players' Pavilion Dressing Room & Walk-Out | 3D Indian Bowler & Delivery Sync |
| :---: | :---: | :---: |
| ![Stadium Outfield](docs/images/stadium_outfield.jpg) | ![Pavilion Dressing Room](docs/images/pavilion_dressing_room.jpg) | ![Indian Bowler](docs/images/indian_bowler_model.jpg) |

### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly.

## Key Features

### 1. Wankhede-Style Day & Night International Stadium + 3-Story Pavilion
- **Procedural Stadium & Lighting ([`StadiumBuilder.cs`](Assets/Scripts/Environment/StadiumBuilder.cs), [`StadiumPyroAndLightShow.cs`](Assets/Scripts/Environment/StadiumPyroAndLightShow.cs)):**
  - 10 mowed turf rings, 3 parallel clay pitches, 30-yard inner circle, white boundary rope, LED perimeter boards, curved louver concrete facade, cantilever steel truss roof, bowler's-end glass pavilion, matte-black sight screens, and live 3D Jumbotrons.
  - **Day / Night Match Toggle (`[N]` or Jumbotron button):** Switches between crystal-clear Daytime sky (`Red Test Leather Ball`) and Deep Night Match mode (`White ODI/T20 Ball`) with 4 corner floodlight towers, glowing `6×4` HDR LED panels, additive volumetric light beam cones, Global Volume Bloom, and zero fog.
  - **Night Match Fireworks & VR-Safe Floodlight Pulse:** On every **Six** or **Wicket** in Night Mode, 8 rim launchers fire multi-color chrysanthemum fireworks (`3.5s`) while the 4 floodlights & LED boards run a smooth `2.5 Hz` celebratory pulse (`3.0s`).
- **3-Story Square-of-the-Wicket Pavilion & Dressing Room ([`PavilionPropBuilder.cs`](Assets/Scripts/Environment/PavilionPropBuilder.cs)):**
  - Enclosed Players' Dressing Room with coffered ceiling, `#FFE4B5` spotlights, royal-blue carpet runner, tufted leather center bench with 3D batting gloves, walnut locker cubbies stocked with contoured 3D jerseys (`1`, `8`, `18`, `45`), helmets with wire grilles, ribbed 3D leg pads, willow bats, Home/Away dugouts, 1st-floor dressing balcony, and 2nd-floor angled broadcast commentary box.
- **Modular Concrete Bleachers & Animated Crowd ([`ModularBleacherBuilder.cs`](Assets/Scripts/Environment/ModularBleacherBuilder.cs), [`ModularCrowdBuilder.cs`](Assets/Scripts/Environment/ModularCrowdBuilder.cs), [`CrowdAudioManager.cs`](Assets/Scripts/Gameplay/CrowdAudioManager.cs)):**
  - `10,500+` GPU-instanced glossy royal-blue bucket seats with tempered glass guardrails, `~87%` seated LOD crowd with standing ovations, and match-reactive crowd audio + **Live Hinglish / English Commentary ([`CommentaryManager.cs`](Assets/Scripts/Gameplay/CommentaryManager.cs))** with smart audio ducking.
- **Edit-Mode Scene Bake:** Run `VR Cricket → Bake Latest Stadium & UI Into Scene (Edit Mode)` in [`VRCricketSceneSetup.cs`](Assets/Scripts/Editor/VRCricketSceneSetup.cs) to save the stadium and Jumbotron UI permanently into `SampleScene.unity`.

### 2. VR Batsman Avatar, Crease Lock & Two-Handed English Willow Bat
- **OpenXR & Eye Gaze Auto-Config ([`VRCricketXRAutoConfig.cs`](Assets/Scripts/Editor/VRCricketXRAutoConfig.cs)):** Auto-configures `OpenXRLoader`, 7 controller interaction profiles, `EyeGazeInteraction` (`XR_EXT_eye_gaze_interaction`), `USE_INPUT_SYSTEM_POSE_CONTROL`, `USE_STICK_CONTROL_THUMBSTICKS`, and `InteractionLayer 31 = Teleport`.
- **First-Person VR Batsman Avatar ([`VRBatsmanAvatarController.cs`](Assets/Scripts/XR/VRBatsmanAvatarController.cs), [`VRCricketPlayerRig.cs`](Assets/Scripts/XR/VRCricketPlayerRig.cs)):**
  - Auto-height calibration (`5 ft – 6.5 ft`), Teal/White & Red/White kits (`[K]` toggle), ribbed leg pads (`BatsmanPad`), spiked shoes, animated VR controller batting gloves, and 1:1 room-scale XZ tracking with step-out crease detection (`isFrontFootOutOfCrease`).
  - **Unobstructed Downward Vision:** Helmet, upper chest/collar, shoulders, and short sleeves are culled via `PlayerHead` Layer 14 from the VR Main Camera (`nearClipPlane = 0.15m`) with slimmed backward-offset torso alignment so the bat, gloves, and pitch are always clear when looking down.
- **Sculpted English Willow Bat, `25°` Wrist Tilt & Subtle Swing Assist ([`CricketBatVisualBuilder.cs`](Assets/Scripts/XR/CricketBatVisualBuilder.cs), [`TwoHandedVRBat.cs`](Assets/Scripts/XR/TwoHandedVRBat.cs), [`BatCollision.cs`](Assets/Scripts/XR/BatCollision.cs)):**
  - Zero-jitter `MovePosition`/`MoveRotation` follow with `25°` natural wrist tilt, dual-hand rotation blending, subtle skill-preserving `14 cm` swing assist during active swings (`> 3.5 m/s`), and 3 hit zones (**Sweet Spot `1.25x`**, **Blade Edge `0.65x`**, **Toe/Handle**) with dual-hand haptics.
- **Pavilion Spawn, Walk-in-Place (WIP) Locomotion & Exit Auto-Equip ([`PavilionWalkOutSequence.cs`](Assets/Scripts/XR/PavilionWalkOutSequence.cs), [`WalkInPlaceLocomotion.cs`](Assets/Scripts/XR/WalkInPlaceLocomotion.cs)):**
  - Player spawns inside the Dressing Room facing straight through the open double glass doors toward the pitch (`MatchOriginUpCameraForward`), marches in place (`1.5–3.5 Hz` head-bob + arm-swing boost) or clicks `WALK TO CREASE [ENTER]` / `SKIP [X]`, auto-equips the bat into the dominant VR hand on crossing `PavilionExitTrigger`, pauses WIP at the crease for 1:1 room-scale batting, and re-enables WIP after bat contact to run between wickets.

### 3. Adaptive AI Bowler, MS Dhoni Wicket Keeper & 9 Dynamic Fielders
- **120 Hz Ballistic Pitch Bounce, Target-Locked Spin & Bowler Sync ([`BowlerAIAgent.cs`](Assets/Scripts/Gameplay/BowlerAIAgent.cs), [`BowlerController.cs`](Assets/Scripts/Gameplay/BowlerController.cs), [`BowlerAnimationSync.cs`](Assets/Scripts/Gameplay/BowlerAnimationSync.cs), [`BowlerVisualBuilder.cs`](Assets/Scripts/Gameplay/BowlerVisualBuilder.cs), [`BallSpawner.cs`](Assets/Scripts/Gameplay/BallSpawner.cs), [`BallPhysics.cs`](Assets/Scripts/Physics/BallPhysics.cs)):**
  - Indian team-kit bowler (`Sky-Blue / Royal-Blue` + optional `.fbx`/`.glb` drop-in via [`BowlerModelImporter.cs`](Assets/Scripts/Editor/BowlerModelImporter.cs)), `14.0m` Fast / `5.0m` Spin run-up, `OnBowlerReleaseFrame` 12 o'clock apex release from `BowlerHandSocket`, `120 Hz` `ContinuousDynamic` physics with `CricketPitchMaterial` (`0.72` bounce), distinct arrival heights for Yorker (`0.10–0.28m`), Full (`0.45–0.70m`), Good (`0.85–1.15m`) & Bouncer (`1.45–1.85m`), target-locked single-impulse spin turn (`0.25–0.65m`), and zero red trajectory line clutter.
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
  - Toggleable VR World-Space Lab Panel via **`[Y]`** or the Jumbotron **`EYE LAB [Y]`** button.

### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly.

## Controls

| Action | VR (Quest / OpenXR) | PC / Simulator |
| ### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly. | ### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly. | ### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly. |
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
| Toggle Eye-Tracking Lab Panel | Click `EYE LAB [Y]` on Jumbotron | **`Y`** |
| 5-Pt Eye Calibration / 74-Pt / 12-Pt / Sim Gaze | Click buttons in Eye Lab Panel | **`F5`** / **`F6`** / **`F7`** / **`F8`** |
| Walk Out / Teleport to Crease / WIP Sim | Click prompt or march in place | **`Enter`** / **`X`** / **`Shift + W`** |
| Export Match Telemetry CSV / Exit | Click `EXPORT CSV` / `EXIT` on Speed Stand | Click buttons |

### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly.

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

### 7. Match Telemetry CSV Logger & Export/Exit UI (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball Telemetry ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Automatically records every delivery (`Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X/Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`) into **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**.
- **VR Scoreboard `EXPORT CSV` & `EXIT` Buttons ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Clickable right below the Bowling Speed Meter to export CSV on demand or flush & quit cleanly.

## Getting Started

1. Clone the repository and open the folder in **Unity Hub (`6000.6.6f1`)**.
2. Open [`Assets/Scenes/SampleScene.unity`](Assets/Scenes/SampleScene.unity).
3. To test in **VR**, connect your **Meta Quest 3S / Quest Pro / Vive Pro Eye** via OpenXR and press **Play**.
4. To test on **PC without a headset**, disconnect the headset link and press **Play** (`XR Interaction Simulator` activates automatically).
5. Use **`[N]`** for Day/Night mode, **`[C]`** for Desktop Broadcast camera views, **`[Y]`** for the Eye-Tracking Research Lab, and **`[O]`** for Temporal Occlusion Training.
