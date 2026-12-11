# VR Cricket Simulator, Match Chase, Temporal Occlusion & Eye-Tracking Research Lab

A **Unity 6 (`6000.6.6f1`) + URP + OpenXR** Virtual Reality Cricket Simulator built for **Meta Quest 3S / PCVR / Vive Pro Eye / Quest Pro** (with full **XR Interaction Simulator** desktop fallback), featuring a VR-optimized **72–90 FPS** Wankhede-style Day/Night international stadium, enclosed 3-Story Pavilion Dressing Room with automatic exit bat-equip, complete **1 / 5 / 10 / 20 Overs Target Chase Match Mode** with 5-bowler ICC rotation, `90 Hz` ballistic pitch bounce & target-locked spin physics, two-handed `+Z` flat-face batting with ground-tap haptics/SFX, high-contrast saturated **Red Leather Cricket Ball** in both Day & Night modes with post-hit white/gold trail, **Third Umpire DRS (3D Hawkeye)** & unified instant replays, **32-column Match Telemetry CSV Export**, a **Temporal Occlusion Visual Anticipation Training Lab** (*Müller et al., 2024*), and a **VR Eye-Tracking & Spatial Validation Lab** (*Schuetz & Fiehler, 2022*).

---

## Output Previews

| Wankhede-Style Stadium, Outfield & Fielding | Players' Pavilion Dressing Room & Walk-Out | 3D Indian Bowler & Delivery Sync |
| :---: | :---: | :---: |
| ![Stadium Outfield](docs/images/stadium_outfield.jpg) | ![Pavilion Dressing Room](docs/images/pavilion_dressing_room.jpg) | ![Indian Bowler](docs/images/indian_bowler_model.jpg) |

---

## Key Features

### 1. Complete VR Cricket Match Mode & Difficulty Selector (`MatchModeManager.cs`, `CricketGameManager.cs`, `PavilionWalkOutSequence.cs`)
- **Two Distinct Game Modes:**
  - **`FREESTYLE / PRACTICE`:** Unlimited net/match practice with instant delivery & speed control.
  - **`MATCH MODE (1 / 5 / 10 / 20 OVERS TARGET CHASE)`:** Simulated 1st-innings AI opponent total (`IND vs AUS`, e.g., `1 Ov: 12–18 / 16–24`, `5 Ov: 45–60 / 58–78`, `10 Ov: 85–110 / 105–140`, `20 Ov: 155–185 / 180–225`), **10 Wickets** in hand, and 6 legal deliveries per over.
- **5-Bowler ICC Rotation & Match Progression:**
  - Rotates 5 distinct bowlers (`M. Starc #56` Left-Arm Fast, `P. Cummins #30` Right-Arm Fast, `N. Lyon #67` Off-Spinner, `A. Zampa #88` Leg-Spinner, `J. Hazlewood #38` Death Yorker Specialist) at the end of every over—strictly enforcing no consecutive overs by the same bowler, rotating strike on odd runs (`1`/`3`) & over ends, and switching `FieldingManager` between `Powerplay`, `Balanced`, and `DeathOvers`.
  - **Extras & Free Hit:** `Wide` & `No-Ball` award `+1` run without incrementing legal ball count; a front-foot No-Ball arms **`FREE HIT!`** on the next delivery (protecting against `Bowled`, `Caught`, and `LBW`).
- **Pavilion Setup Board & Live Jumbotron Chase HUD ([`VRScoreboardUI.cs`](Assets/Scripts/XR/VRScoreboardUI.cs)):**
  - Inside the Pavilion Dressing Room, choose **`EASY (NEWBIE MODE)`** vs **`HARD (PRO)`** and **`FREESTYLE` / `1 OVER` / `5 OVERS` / `10 OVERS` / `20 OVERS`**.
  - On the Jumbotron, view live `SCORE: Runs/Wickets (Max 10)`, `OVERS`, `TARGET`, `CRR / RRR`, `NEED X RUNS OFF Y BALLS`, active bowler, and **`DRS` reviews remaining**.
  - On Chase Victory (`Runs >= Target`) or Match Loss / Tie, triggers Victory fireworks + celebratory commentary and shows the opaque **`Jumbotron_MatchFinale_Overlay`** (`TOP SHOT`, `4s/6s`, `Strike Rate`, **`PLAY AGAIN`**, and **`EXPORT CSV & EXIT`**).

### 2. Wankhede-Style Day/Night Stadium, 3-Story Pavilion & 72–90 FPS VR Optimization
- **72–90 FPS URP + OpenXR Optimization ([`PC_RPAsset.asset`](Assets/Settings/PC_RPAsset.asset), [`VRCricketXRAutoConfig.cs`](Assets/Scripts/Editor/VRCricketXRAutoConfig.cs), [`StadiumBuilder.cs`](Assets/Scripts/Environment/StadiumBuilder.cs)):**
  - Enforces **OpenXR `SinglePassInstanced`** rendering, `2x MSAA`, `1024px` Main-Light shadows (`45m`, `2` cascades, soft shadow quality `1`, additional light shadows disabled), disabled Depth/Opaque copy passes & SSAO, **Fixed Foveated Rendering (`0.65`)**, and `Time.fixedDeltaTime = 0.0111f` (`90 Hz`) physics.
  - `CombineStaticChildrenByMaterial()` merges static stadium bleachers, bucket seats, tempered glass, fascia, and steel roof trusses into static sub-mesh batches (`ShadowCastingMode.Off` on bleachers/seats), paired with zero-`Animator` GPU-instanced crowd (`ModularCrowdBuilder.cs`) and throttled zero-allocation `Update()` loops across `FielderAI`, `FieldingManager`, `WicketKeeperController`, `BallSmoothPursuitGazeTracker`, and `MatchTelemetryLogger`.
- **Day / Night Match Toggle (`[N]` or Jumbotron Button) & Fireworks ([`StadiumPyroAndLightShow.cs`](Assets/Scripts/Environment/StadiumPyroAndLightShow.cs)):**
  - Switches between crisp Daytime lighting and Deep Night Match mode with 4 corner floodlight towers, glowing `6×4` HDR LED arrays, volumetric light beam cones, Global Volume Bloom, 8-launcher **Six/Wicket/Victory** fireworks, and **Live Hinglish / English Commentary ([`CommentaryManager.cs`](Assets/Scripts/Gameplay/CommentaryManager.cs))**.
- **3-Story Pavilion & Dressing Room ([`PavilionPropBuilder.cs`](Assets/Scripts/Environment/PavilionPropBuilder.cs)):**
  - Enclosed Players' Dressing Room with coffered ceiling, `#FFE4B5` spotlights, royal-blue carpet runner, tufted leather center bench with 3D gloves, walnut lockers stocked with contoured 3D jerseys (`1`, `8`, `18`, `45`), helmets with wire grilles, ribbed 3D leg pads, willow bats, Home/Away dugouts, 1st-floor balcony, and 2nd-floor commentary booth.
- **Edit-Mode Scene Bake:** Run `VR Cricket → Bake Latest Stadium & UI Into Scene (Edit Mode)` in [`VRCricketSceneSetup.cs`](Assets/Scripts/Editor/VRCricketSceneSetup.cs).

### 3. VR Batsman First-Person View, Two-Handed Bat, Ground Tap SFX & Red Ball Visibility
- **Clean First-Person VR Vision ([`VRBatsmanAvatarController.cs`](Assets/Scripts/XR/VRBatsmanAvatarController.cs), [`VRLegPadsController.cs`](Assets/Scripts/XR/VRLegPadsController.cs), [`VRCricketPlayerRig.cs`](Assets/Scripts/XR/VRCricketPlayerRig.cs)):**
  - Only the **two white batting gloves** and **held cricket bat** render to the VR Main Camera when looking down (`PlayerHead` Layer culling + disabled body/pad visual clutter), while invisible yaw-stabilized `BatsmanPad` colliders stay anchored at the crease for accurate LBW impact detection.
- **Pavilion Spawn & Exit Auto-Equip ([`PavilionWalkOutSequence.cs`](Assets/Scripts/XR/PavilionWalkOutSequence.cs)):**
  - Player spawns inside the Pavilion Dressing Room facing straight through the open double glass doors toward the center pitch (`WALK TO CREASE [ENTER]` or `SKIP [X]`), and the bat auto-equips into the dominant VR hand upon crossing `PavilionExitTrigger` *(Walk-in-Place locomotion removed for pure room-scale crease stability)*.
- **Gimbal-Safe Two-Handed Bat & Ground Tap Feedback ([`CricketBatVisualBuilder.cs`](Assets/Scripts/XR/CricketBatVisualBuilder.cs), [`TwoHandedVRBat.cs`](Assets/Scripts/XR/TwoHandedVRBat.cs), [`BatCollision.cs`](Assets/Scripts/XR/BatCollision.cs), [`BatGroundTapFeedback.cs`](Assets/Scripts/XR/BatGroundTapFeedback.cs)):**
  - Correct `+Z` flat willow hitting face forward toward the bowler with gimbal-safe `FromToRotation` two-hand grip, `25°` ergonomic wrist tilt, subtle `±12°` clamped swing assist (`14 cm` Hard / `30 cm` Easy), and clamped post-hit exit speeds (`18–42 m/s` SweetSpot, `8–30 m/s` Edge).
  - **`BatGroundTapFeedback.cs`:** `BatToeSensor` (`0.04m` trigger) plays velocity-scaled willow-on-clay tap SFX (`0.25–0.85` volume) and crisp controller haptics (`0.25` amplitude, `0.04s`) when taking guard on pitch/ground surfaces, with `0.22s` cooldown and `> 0.03m` lift-reset anti-spam.
- **High-Contrast Red Leather Ball & Post-Hit Trail ([`BallPhysics.cs`](Assets/Scripts/Physics/BallPhysics.cs), [`CricketBall.prefab`](Assets/Prefabs/CricketBall.prefab)):**
  - Uses a rich saturated **Red Leather Cricket Ball** in both Day Mode and Night Mode (low-glare `_Smoothness = 0.26`, pure red `_EmissionColor`) so floodlight Bloom never washes the ball out to white.
  - Keeps `TrailRenderer` off pre-hit, activates a transparent **White-to-Gold `TrailRenderer`** (`0.45s`, `0.08m -> 0.0m`) upon `OnBatHit`, enforces exact world collider radius (`ballRadius / scale`), scales smoothly with distance (`1.0x -> 2.2x`), disables Unity 6 `m_SmallMeshCulling`, and cancels Temporal Occlusion on bat contact.

### 4. Adaptive AI Bowler, MS Dhoni Wicket Keeper & 9 Fielders with Pitch Keep-Out Zone
- **Bowler Run-Up Sync & Target-Locked Physics ([`BowlerController.cs`](Assets/Scripts/Gameplay/BowlerController.cs), [`BowlerAnimationSync.cs`](Assets/Scripts/Gameplay/BowlerAnimationSync.cs), [`BowlerAIAgent.cs`](Assets/Scripts/Gameplay/BowlerAIAgent.cs), [`BallSpawner.cs`](Assets/Scripts/Gameplay/BallSpawner.cs)):**
  - `14.0m` Fast / `5.0m` Spin run-up synced to `OnBowlerReleaseFrame` at the 12 o'clock apex from `BowlerHandSocket`, `ContinuousDynamic` pitch contact with distinct arrival heights (Yorker `0.10–0.28m`, Full `0.45–0.70m`, Good `0.85–1.15m`, Bouncer `1.45–1.85m`), target-locked single-impulse spin turn (`0.25–0.65m`), and zero red debug trajectory lines.
- **MS Dhoni Style Wicket Keeper ([`WicketKeeperController.cs`](Assets/Scripts/Gameplay/WicketKeeperController.cs), [`MSDhoniKeeperBuilder.cs`](Assets/Scripts/Gameplay/MSDhoniKeeperBuilder.cs)):**
  - Authentic `BehindStumps` depth (`12–14m` Fast / `1.4m` Spin), 2-bone IK tracking, dives, caught-behind, lightning stumpings, and `IsReturningBallToBowler` lock.
- **9 Dynamic Fielders & Strict Pitch Keep-Out Zone ([`FieldingManager.cs`](Assets/Scripts/Gameplay/FieldingManager.cs), [`FielderAI.cs`](Assets/Scripts/Gameplay/FielderAI.cs)):**
  - Reacts to bowler plan, 8-zone wagon-wheel boundary repeats, step-outs, 3-dot-ball squeezes, and RH/LH switches (`AreAllFieldersSet()` bowling lock).
  - Hard **Pitch Keep-Out Zone** (`|X| < 5.5m`, `|Z| < 12.5m`) prevents any fielder from spawning on, standing on, or running across the 3 central clay pitch strips.

### 5. MCC 5-Step LBW, Third Umpire DRS (3D Hawkeye) & Unified Instant Replay
- **Third Umpire DRS ([`LBWSystem.cs`](Assets/Scripts/Gameplay/LBWSystem.cs), [`CricketLBWManager.cs`](Assets/Scripts/Gameplay/CricketLBWManager.cs), [`ThirdUmpireDRSManager.cs`](Assets/Scripts/Gameplay/ThirdUmpireDRSManager.cs)):**
  - Trigger via VR **T-Sign Gesture** (both hands raised & within `0.25m` for `0.6s`) or **`REVIEW LBW [T]`** button (`2` reviews per innings).
  - Runs Front-Foot No-Ball check -> UltraEdge waveform -> 3D Hawkeye ball-tracking (Layer 15 visible on Jumbotron only), then **auto-hides the opaque DRS overlay after `3.5s`** or immediately on **`BOWL NEXT BALL`**.
- **Zero-Impact Broadcast & Unified Highlights ([`BroadcastCameraRig.cs`](Assets/Scripts/Gameplay/BroadcastCameraRig.cs), [`MatchHighlightManager.cs`](Assets/Scripts/Gameplay/MatchHighlightManager.cs), [`WicketHighlightRecorder.cs`](Assets/Scripts/Gameplay/WicketHighlightRecorder.cs)):**
  - Secondary broadcast & highlight capture cameras remain disabled by default in VR (`Only Main VR Camera renders`) and activate on demand via **`[C]` / `[M]`**, saving `0.5x` Jumbotron replays (`[P]` Replay Last) & async `.avi` highlight clips to `Highlights/`.

### 6. Temporal Occlusion Training Lab (Müller et al., 2024)
- **Occlusion & Replay ([`TemporalOcclusionManager.cs`](Assets/Scripts/Gameplay/TemporalOcclusionManager.cs), [`TemporalOcclusionTrainingUI.cs`](Assets/Scripts/XR/TemporalOcclusionTrainingUI.cs)):**
  - Toggleable via **`[O]`** with `PreReleaseMinus80ms`, `AtRelease0ms`, `PostRelease80ms`, `PostRelease160ms`, and `PreBounce` windows, Perception-Only & Perception-Action modes, Point-Light Display, `1.25x` speed, Pressure Mode, and automatic post-hit occlusion cancellation.

### 7. VR Eye-Tracking & Spatial Validation Lab (Schuetz & Fiehler, 2022)
- **OpenXR Eye Gaze, Head-Gaze Cone & Validation ([`VREyeTrackingManager.cs`](Assets/Scripts/EyeTracking/VREyeTrackingManager.cs), [`EyeTrackingValidationSuite.cs`](Assets/Scripts/EyeTracking/EyeTrackingValidationSuite.cs), [`BallSmoothPursuitGazeTracker.cs`](Assets/Scripts/EyeTracking/BallSmoothPursuitGazeTracker.cs), [`EyeTrackingLabUI.cs`](Assets/Scripts/EyeTracking/EyeTrackingLabUI.cs)):**
  - Supports OpenXR `XR_EXT_eye_gaze_interaction` + binocular `EyesData` with subtle Head-Gaze cone assist & Simulated Eye Gaze fallback, **5-Point Calibration (`[F5]`)**, **74-Target / 12-Target Spatial Validation (`[F6]` / `[F7]`)**, Holmqvist metrics, FOV error heatmap PNGs, and ball smooth-pursuit CSV logging (`[Y]`).

### 8. Extended 32-Column Match Telemetry CSV Logger (`MatchTelemetryLogger.cs`)
- **Crash-Safe Per-Ball CSV ([`MatchTelemetryLogger.cs`](Assets/Scripts/Gameplay/MatchTelemetryLogger.cs)):**
  - Writes every ball incrementally to **`Desktop/CricketVR_MatchData/CricketVR_Telemetry_YYYYMMDD_HHMMSS.csv`**:
    `Timestamp_IST`, `Ball_Number`, `Over_Ball`, `Difficulty_Mode`, `Bowler_Type`, `Delivery_Length`, `Batsman_Stance`, `Ball_Release_Speed_KMPH`, `Ball_PostBounce_Speed_KMPH`, `Pitch_Bounce_X`, `Pitch_Bounce_Z`, `Delivery_Line`, `Crease_Arrival_Height_M`, `Eye_Gaze_Target_At_Release`, `Ball_Tracking_Lock_Ratio_%`, `First_Eye_Fixation_Latency_MS`, `Avg_Gaze_Error_Deg`, `Bat_Contact_Made`, `Bat_Swing_Speed_MPS`, `Bat_Contact_Zone`, `Shot_Power_Exit_Speed_KMPH`, `Shot_Launch_Angle_Deg`, `Shot_Direction_Zone`, `Ball_Outcome`, `DRS_Reviewed`, `Third_Umpire_Verdict`, `Game_Mode`, `Target_Score`, `Runs_Needed`, `Balls_Remaining`, `Bowler_Name_Style`, `Match_Result`.
- **Scoreboard Controls:** Click **`EXPORT CSV`** or **`EXIT`** on the Speed Meter Stand (or **`EXPORT CSV & EXIT`** on the Match Finale overlay).

---

## Controls

| Action | VR (Quest / OpenXR) | PC / Simulator |
| :--- | :--- | :--- |
| **Select Difficulty & Match Format** | Click `EASY / HARD` & `FREESTYLE / 1 / 5 / 10 / 20 OVERS` in Dressing Room | Click Pavilion Board or `MODE:` on Jumbotron |
| **Walk Out / Skip to Crease** | Click `WALK TO CREASE` / `SKIP` button | **`Enter`** / **`X`** |
| **Grab Bat (1-Hand / 2-Hand)** | Left / Right **Grip** | Click `HOLD BAT [G]` or press **`G`** |
| **Swing / Hit Ball** | Swing controller(s) naturally | Move mouse / XR Simulator hands |
| **Bowl Next Ball** | Click `BOWL NEXT [SPACE]` on Jumbotron | **`Space`** or **`B`** |
| **Fast / Spin Bowler** | Click `FAST BOWLER` / `SPIN BOWLER [S]` | **`S`** |
| **Toggle AI Bowler / Cycle Preset** | Click `AI [A]` or Preset button | **`A`** / **`T`** (`1`–`5` presets) |
| **Cycle Fielding Preset** | Click `FIELDING` on Jumbotron | **`F`** |
| **Third Umpire DRS Review** | Raise & cross both controllers (**T-Sign**) or click `REVIEW LBW [T]` | **`T`** |
| **Replay Last Highlight** | Click `REPLAY LAST [P]` on Jumbotron | **`P`** |
| **Toggle Day / Night Match** | Click `MODE: DAY/NIGHT` on Jumbotron | **`N`** |
| **Take Guard / Switch RH-LH** | Click `TAKE GUARD [R]` / `SWITCH RH/LH` | **`R`** / Click `SWITCH RH/LH` |
| **Toggle Desktop Broadcast Cam** | — | **`C`** / **`M`** |
| **Toggle Temporal Occlusion Lab** | — | **`O`** |
| **Toggle Eye-Tracking Lab Panel** | Click `EYE LAB [Y]` on Jumbotron | **`Y`** |
| **5-Pt Calib / 74-Pt / 12-Pt / Sim Gaze** | Click buttons in Eye Lab Panel | **`F5`** / **`F6`** / **`F7`** / **`F8`** |
| **Export Telemetry CSV / Exit** | Click `EXPORT CSV` / `EXIT` on Speed Stand | Click buttons |

---

## Tech Stack & Project Structure

- **Unity Version:** `6000.6.6f1`
- **Render Pipeline:** Universal Render Pipeline (`17.6.0`, Forward Rendering, `SinglePassInstanced` XR Stereo, `2x MSAA`, `FFR 0.65`)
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
│   │   ├── BowlerModelImporter.cs
│   │   ├── VRCricketSceneSetup.cs
│   │   ├── VRCricketXRAutoConfig.cs
│   │   └── WicketKeeperModelImporter.cs
│   ├── Environment/
│   │   ├── ModularBleacherBuilder.cs
│   │   ├── ModularCrowdBuilder.cs
│   │   ├── PavilionPropBuilder.cs
│   │   ├── StadiumBuilder.cs
│   │   └── StadiumPyroAndLightShow.cs
│   ├── EyeTracking/
│   │   ├── BallSmoothPursuitGazeTracker.cs
│   │   ├── EyeTrackingLabUI.cs
│   │   ├── EyeTrackingValidationSuite.cs
│   │   └── VREyeTrackingManager.cs
│   ├── Gameplay/
│   │   ├── BallOutcomeTracker.cs
│   │   ├── BallSpawner.cs
│   │   ├── BowlerAIAgent.cs
│   │   ├── BowlerAnimationSync.cs
│   │   ├── BowlerController.cs
│   │   ├── BowlerVisualBuilder.cs
│   │   ├── BroadcastCameraRig.cs
│   │   ├── CommentaryManager.cs
│   │   ├── CricketGameManager.cs
│   │   ├── CricketLBWManager.cs
│   │   ├── CricketSceneBootstrapper.cs
│   │   ├── CrowdAudioManager.cs
│   │   ├── FielderAI.cs
│   │   ├── FielderVisualBuilder.cs
│   │   ├── FieldingManager.cs
│   │   ├── LBWSystem.cs
│   │   ├── MSDhoniKeeperBuilder.cs
│   │   ├── MatchHighlightManager.cs
│   │   ├── MatchModeManager.cs
│   │   ├── MatchTelemetryLogger.cs
│   │   ├── StumpsController.cs
│   │   ├── TemporalOcclusionManager.cs
│   │   ├── ThirdUmpireDRSManager.cs
│   │   ├── WicketHighlightRecorder.cs
│   │   └── WicketKeeperController.cs
│   ├── Physics/
│   │   └── BallPhysics.cs
│   └── XR/
│       ├── AdjustVRMenuDisplay.cs
│       ├── BatCollision.cs
│       ├── BatGroundTapFeedback.cs
│       ├── BatImpactHapticFeedback.cs
│       ├── BatSoundImpact.cs
│       ├── BatSwingController.cs
│       ├── BatSwingInstance.cs
│       ├── CricketBatVisualBuilder.cs
│       ├── HeavyBallImpactFeel.cs
│       ├── PavilionWalkOutSequence.cs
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
5. Inside the Pavilion Dressing Room, select **`EASY` / `HARD`** and **`FREESTYLE` or `1 / 5 / 10 / 20 OVERS`**, walk out through the double glass doors onto the crease, tap the pitch for guard SFX/haptics, and start chasing the target!
