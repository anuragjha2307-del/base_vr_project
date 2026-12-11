using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;

[InitializeOnLoad]
public static class VRCricketXRAutoConfig
{
    private const string OpenXRLoaderTypeName = "UnityEngine.XR.OpenXR.OpenXRLoader";
    private const string SessionKey = "VRCricket_OpenXR_Configured_v4";

    static VRCricketXRAutoConfig()
    {
        EditorApplication.delayCall += () =>
        {
            if (!SessionState.GetBool(SessionKey, false))
            {
                SessionState.SetBool(SessionKey, true);
                EnsureOpenXRConfigured(false);
            }
        };
    }

    [MenuItem("VR Cricket/Configure OpenXR for VR Headset", false, 3)]
    public static void ConfigureOpenXRMenu()
    {
        EnsureOpenXRConfigured(true);
    }

    public static void EnsureOpenXRConfigured(bool verbose)
    {
        try
        {
            ConfigureBuildTarget(BuildTargetGroup.Standalone, verbose);
            ConfigureBuildTarget(BuildTargetGroup.Android, verbose);
            EnsureProjectValidationRulesResolved(verbose);
        }
        catch (Exception ex)
        {
            if (verbose)
            {
                Debug.LogWarning($"[VR Cricket] OpenXR auto-configuration skipped: {ex.Message}");
            }
        }
    }

    private static void EnsureProjectValidationRulesResolved(bool verbose)
    {
        if (!PlayerSettings.runInBackground)
        {
            PlayerSettings.runInBackground = true;
        }

        EnsureDefineSymbol(NamedBuildTarget.Standalone, "USE_INPUT_SYSTEM_POSE_CONTROL");
        EnsureDefineSymbol(NamedBuildTarget.Standalone, "USE_STICK_CONTROL_THUMBSTICKS");
        EnsureDefineSymbol(NamedBuildTarget.Android, "USE_INPUT_SYSTEM_POSE_CONTROL");
        EnsureDefineSymbol(NamedBuildTarget.Android, "USE_STICK_CONTROL_THUMBSTICKS");

        EnsureTeleportInteractionLayer();

        if (!EditorApplication.isPlayingOrWillChangePlaymode &&
            !File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset"))
        {
            TMP_PackageResourceImporter.ImportResources(true, false, false);
            if (verbose)
            {
                Debug.Log("<color=green>[VR Cricket]</color> Imported TMP Essential Resources.");
            }
        }
    }

    private static void EnsureDefineSymbol(NamedBuildTarget target, string defineName)
    {
        string raw = PlayerSettings.GetScriptingDefineSymbols(target);
        var defines = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!defines.Contains(defineName))
        {
            defines.Add(defineName);
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", defines));
        }
    }

    private static void EnsureTeleportInteractionLayer()
    {
        ScriptableObject layerSettings = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/XRI/Settings/Resources/InteractionLayerSettings.asset");
        if (layerSettings == null) return;

        SerializedObject so = new SerializedObject(layerSettings);
        SerializedProperty namesProp = so.FindProperty("m_LayerNames");
        if (namesProp != null && namesProp.arraySize > 31)
        {
            SerializedProperty slot31 = namesProp.GetArrayElementAtIndex(31);
            if (string.IsNullOrEmpty(slot31.stringValue))
            {
                slot31.stringValue = "Teleport";
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(layerSettings);
                AssetDatabase.SaveAssets();
            }
        }
    }

    private static void ConfigureBuildTarget(BuildTargetGroup targetGroup, bool verbose)
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perBuildTarget) || perBuildTarget == null)
        {
            // Trigger creation via Settings window or AssetDatabase search
            string[] guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
            if (guids.Length > 0)
            {
                perBuildTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }

            if (perBuildTarget == null)
            {
                perBuildTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                if (!AssetDatabase.IsValidFolder("Assets/XR"))
                {
                    AssetDatabase.CreateFolder("Assets", "XR");
                }
                AssetDatabase.CreateAsset(perBuildTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perBuildTarget, true);
            }
        }

        if (!perBuildTarget.HasSettingsForBuildTarget(targetGroup))
        {
            perBuildTarget.CreateDefaultSettingsForBuildTarget(targetGroup);
        }

        if (!perBuildTarget.HasManagerSettingsForBuildTarget(targetGroup))
        {
            perBuildTarget.CreateDefaultManagerSettingsForBuildTarget(targetGroup);
        }

        XRGeneralSettings generalSettings = perBuildTarget.SettingsForBuildTarget(targetGroup);
        XRManagerSettings managerSettings = perBuildTarget.ManagerSettingsForBuildTarget(targetGroup);

        if (generalSettings != null)
        {
            generalSettings.InitManagerOnStart = true;
        }

        if (managerSettings != null && !XRPackageMetadataStore.IsLoaderAssigned(OpenXRLoaderTypeName, targetGroup))
        {
            XRPackageMetadataStore.AssignLoader(managerSettings, OpenXRLoaderTypeName, targetGroup);
        }

        // Enable standard VR controller interaction profiles
        FeatureHelpers.RefreshFeatures(targetGroup);
        EnableProfile(targetGroup, OculusTouchControllerProfile.featureId);
        EnableProfile(targetGroup, MetaQuestTouchProControllerProfile.featureId);
        EnableProfile(targetGroup, MetaQuestTouchPlusControllerProfile.featureId);
        EnableProfile(targetGroup, ValveIndexControllerProfile.featureId);
        EnableProfile(targetGroup, HTCViveControllerProfile.featureId);
        EnableProfile(targetGroup, MicrosoftMotionControllerProfile.featureId);
        EnableProfile(targetGroup, KHRSimpleControllerProfile.featureId);
        // Enable OpenXR Eye Gaze Interaction Profile (XR_EXT_eye_gaze_interaction) for Vive Pro Eye / Quest Pro
        EnableProfile(targetGroup, EyeGazeInteraction.featureId);

        EditorUtility.SetDirty(perBuildTarget);
        if (generalSettings != null) EditorUtility.SetDirty(generalSettings);
        if (managerSettings != null) EditorUtility.SetDirty(managerSettings);

        var openXRSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(targetGroup);
        if (openXRSettings != null)
        {
            openXRSettings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
            EditorUtility.SetDirty(openXRSettings);
        }

        AssetDatabase.SaveAssets();

        if (verbose)
        {
            Debug.Log($"<color=green>[VR Cricket]</color> OpenXR Loader & Controller Profiles enabled for {targetGroup}.");
        }
    }

    private static void EnableProfile(BuildTargetGroup group, string featureId)
    {
        if (string.IsNullOrEmpty(featureId)) return;
        OpenXRFeature feature = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, featureId);
        if (feature != null && !feature.enabled)
        {
            feature.enabled = true;
            EditorUtility.SetDirty(feature);
        }
    }
}
