using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Management;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Configures room-scale VR tracking, locks the batsman statically at the batting crease
/// (disabling XR locomotion drift), aligns stance inside the crease, ensures URP XR rendering,
/// and provides an Editor Game View monitor camera when the headset is resting/idle.
/// </summary>
[RequireComponent(typeof(XROrigin))]
public class VRCricketPlayerRig : MonoBehaviour
{
    public enum BatsmanStance
    {
        RightHanded,
        LeftHanded
    }

    [Header("Batsman Configuration")]
    public BatsmanStance stance = BatsmanStance.RightHanded;
    [Tooltip("Horizontal guard offset from middle stump (-0.35m puts RH batsman comfortably outside leg stump)")]
    public float rightHandedGuardX = -0.35f;
    public float leftHandedGuardX = 0.35f;
    [Tooltip("Static batting position Z inside the popping crease (Popping crease is at 1.22m, stumps at 0m)")]
    public float battingCreaseZ = 0.90f;
    [Tooltip("Keeps the VR batsman static at the crease by disabling thumbstick/teleport locomotion drift")]
    public bool lockBatsmanAtCrease = true;

    [Header("Crease Placement")]
    [Tooltip("World position of the batting popping crease center (Z = 1.22m)")]
    public Transform poppingCreaseMarker;
    public float floorYOffset = 0.0f;

    [Header("Simulator & Desktop View")]
    public bool disableSimulatorWhenHmdActive = true;
    [Tooltip("Renders a clean mono view to Unity Game View when OpenXR headset is resting/idle")]
    public bool enableDesktopMonitorCameraInEditor = true;

    private XROrigin _xrOrigin;
    private Camera _desktopMonitorCamera;
    private bool _checkedHmd = false;
    private bool _recenteredOnFirstHmdPose = false;
    private readonly List<XRDisplaySubsystem> _displaySubsystems = new List<XRDisplaySubsystem>();

    private void Awake()
    {
        _xrOrigin = GetComponent<XROrigin>();
        ConfigureXROrigin();
        if (lockBatsmanAtCrease)
        {
            DisableLocomotionDrift();
        }
    }

    private void Start()
    {
        bool walkOutActive = PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive;
        if (!walkOutActive)
        {
            RecenterAtCrease();
        }
        EvaluateHmdVsSimulator();
        EnsureDesktopMonitorCamera();

        if (GetComponent<VRBatsmanAvatarController>() == null)
        {
            gameObject.AddComponent<VRBatsmanAvatarController>();
        }
    }

    private void Update()
    {
        if (!_checkedHmd && Time.frameCount > 5)
        {
            _checkedHmd = true;
            EvaluateHmdVsSimulator();
        }

        // Once the HMD reports its first real-world room-scale offset, snap cleanly inside the crease
        // ONLY when not currently inside the Pavilion Dressing Room / Walk-Out sequence!
        bool walkOutActive = PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive;
        if (!walkOutActive && !_recenteredOnFirstHmdPose && _xrOrigin != null && _xrOrigin.Camera != null &&
            _xrOrigin.Camera.transform.localPosition.sqrMagnitude > 0.001f)
        {
            _recenteredOnFirstHmdPose = true;
            RecenterAtCrease();
        }

        if (_desktopMonitorCamera != null && _xrOrigin != null && _xrOrigin.Camera != null)
        {
            bool hmdHasHeight = _xrOrigin.Camera.transform.localPosition.y > 0.3f;
            _desktopMonitorCamera.transform.localPosition = hmdHasHeight ? Vector3.zero : new Vector3(0f, 1.65f, 0f);
        }

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame && _desktopMonitorCamera != null)
        {
            _desktopMonitorCamera.enabled = !_desktopMonitorCamera.enabled;
        }
#endif
    }

    private void LateUpdate()
    {
        // In PC Simulator mode (no physical HMD), prevent XR Interaction Simulator's [E]/[Q] keys
        // from flying the batsman's camera into the sky or under the pitch.
        if (lockBatsmanAtCrease && !IsXrLoaderOrHmdActive() && _xrOrigin != null && _xrOrigin.Camera != null)
        {
            Vector3 localPos = _xrOrigin.Camera.transform.localPosition;
            float clampedY = Mathf.Clamp(localPos.y, -0.45f, 0.45f);
            if (!Mathf.Approximately(localPos.y, clampedY))
            {
                localPos.y = clampedY;
                _xrOrigin.Camera.transform.localPosition = localPos;
            }
        }
    }

    /// <summary>
    /// Disables all XRI Locomotion providers and CharacterController on the XR Origin
    /// so thumbstick drift, grab-move, or collisions never push the batsman out of the crease.
    /// </summary>
    public void DisableLocomotionDrift()
    {
        var providers = GetComponentsInChildren<LocomotionProvider>(true);
        foreach (var provider in providers)
        {
            provider.enabled = false;
        }

        var mediators = GetComponentsInChildren<LocomotionMediator>(true);
        foreach (var mediator in mediators)
        {
            mediator.enabled = false;
        }

        CharacterController cc = GetComponent<CharacterController>();
        if (cc != null)
        {
            cc.enabled = false;
        }

        Transform locomotionChild = transform.Find("Locomotion");
        if (locomotionChild != null)
        {
            locomotionChild.gameObject.SetActive(false);
        }
    }

    public void ConfigureXROrigin()
    {
        if (_xrOrigin == null) _xrOrigin = GetComponent<XROrigin>();

        bool xrLoaderActive = IsXrLoaderOrHmdActive();
        if (xrLoaderActive)
        {
            _xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        }
        else
        {
            _xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
            _xrOrigin.CameraYOffset = 1.65f;
        }

        if (_xrOrigin.Camera != null)
        {
            _xrOrigin.Camera.farClipPlane = 1000f;
            var uacd = _xrOrigin.Camera.GetComponent<UniversalAdditionalCameraData>();
            if (uacd == null) uacd = _xrOrigin.Camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
            uacd.allowXRRendering = true;
        }
    }

    private bool IsXrLoaderOrHmdActive()
    {
        if (XRGeneralSettings.Instance != null &&
            XRGeneralSettings.Instance.Manager != null &&
            XRGeneralSettings.Instance.Manager.activeLoader != null)
        {
            return true;
        }

        _displaySubsystems.Clear();
        SubsystemManager.GetSubsystems(_displaySubsystems);
        foreach (var display in _displaySubsystems)
        {
            if (display.running) return true;
        }
        return false;
    }

    private void EnsureDesktopMonitorCamera()
    {
#if UNITY_EDITOR
        if (!enableDesktopMonitorCameraInEditor || _xrOrigin == null || _xrOrigin.Camera == null) return;
        if (!IsXrLoaderOrHmdActive()) return;
        if (_desktopMonitorCamera != null) return;

        GameObject monObj = new GameObject("Desktop_Monitor_Camera");
        monObj.transform.SetParent(_xrOrigin.Camera.transform, false);
        monObj.transform.localPosition = Vector3.zero;
        monObj.transform.localRotation = Quaternion.identity;

        _desktopMonitorCamera = monObj.AddComponent<Camera>();
        _desktopMonitorCamera.fieldOfView = 68f;
        _desktopMonitorCamera.nearClipPlane = 0.05f;
        _desktopMonitorCamera.farClipPlane = 1000f;
        _desktopMonitorCamera.depth = 5f;
        _desktopMonitorCamera.stereoTargetEye = StereoTargetEyeMask.None;
        int headLayer = LayerMask.NameToLayer("PlayerHead");
        if (headLayer == -1) headLayer = 14;
        _desktopMonitorCamera.cullingMask &= ~(1 << headLayer);

        var uacd = monObj.AddComponent<UniversalAdditionalCameraData>();
        uacd.allowXRRendering = false;
#endif
    }

    [ContextMenu("Recenter At Batting Crease")]
    public void RecenterAtCrease()
    {
        if (PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive)
        {
            return;
        }

        float guardX = (stance == BatsmanStance.RightHanded) ? rightHandedGuardX : leftHandedGuardX;
        float guardZ = battingCreaseZ;
        if (poppingCreaseMarker != null)
        {
            guardX += poppingCreaseMarker.position.x;
            guardZ = poppingCreaseMarker.position.z - 0.32f; // Stand just inside the popping crease
        }

        transform.rotation = Quaternion.identity;

        if (_xrOrigin != null && _xrOrigin.Camera != null)
        {
            // Move the XR Origin so the batsman's actual head/camera is centered at the guard spot
            Vector3 desiredHeadWorld = new Vector3(guardX, _xrOrigin.Camera.transform.position.y, guardZ);
            _xrOrigin.MoveCameraToWorldLocation(desiredHeadWorld);
            transform.position = new Vector3(transform.position.x, floorYOffset, transform.position.z);
        }
        else
        {
            transform.position = new Vector3(guardX, floorYOffset, guardZ);
        }

        if (VRBatsmanAvatarController.Instance != null)
        {
            VRBatsmanAvatarController.Instance.CalibratePlayerHeight();
        }
    }

    public void SetStance(BatsmanStance newStance)
    {
        stance = newStance;
        RecenterAtCrease();

        TwoHandedVRBat bat = FindAnyObjectByType<TwoHandedVRBat>();
        if (bat != null)
        {
            bat.OnStanceChanged(newStance == BatsmanStance.LeftHanded);
        }
    }

    public void ToggleStance()
    {
        SetStance(stance == BatsmanStance.RightHanded ? BatsmanStance.LeftHanded : BatsmanStance.RightHanded);
    }

    private void EvaluateHmdVsSimulator()
    {
        if (!disableSimulatorWhenHmdActive) return;

        bool xrActive = IsXrLoaderOrHmdActive();
        if (xrActive && _xrOrigin != null)
        {
            _xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        }

        XRInteractionSimulator simulator = FindAnyObjectByType<XRInteractionSimulator>(FindObjectsInactive.Include);
        if (simulator != null)
        {
            simulator.gameObject.SetActive(!xrActive);
            if (xrActive)
            {
                Debug.Log("<color=green>[VR Cricket]</color> OpenXR Headset active (Meta Quest 3S / PCVR)! XRInteractionSimulator disabled.");
            }
            else
            {
                Debug.Log("<color=cyan>[VR Cricket]</color> No OpenXR headset active — XR Interaction Simulator enabled for desktop testing.");
            }
        }
    }
}
