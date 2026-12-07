using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Automatically configures any .fbx / .glb / .obj character model placed inside
/// Assets/Models/Bowler/ as a Humanoid Avatar with embedded materials/textures
/// so it immediately drops into BowlerVisualBuilder with BowlerHandSocket support.
/// </summary>
public class BowlerModelImporter : AssetPostprocessor
{
    private const string BowlerModelsFolder = "Assets/Models/Bowler";

    [InitializeOnLoadMethod]
    private static void EnsureBowlerModelFolderExists()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Models"))
        {
            AssetDatabase.CreateFolder("Assets", "Models");
        }
        if (!AssetDatabase.IsValidFolder(BowlerModelsFolder))
        {
            AssetDatabase.CreateFolder("Assets/Models", "Bowler");
        }
    }

    private void OnPreprocessModel()
    {
        if (!assetPath.Replace("\\", "/").Contains(BowlerModelsFolder)) return;

        ModelImporter importer = assetImporter as ModelImporter;
        if (importer == null) return;

        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.importNormals = ModelImporterNormals.Import;
        importer.globalScale = 1.0f;
        importer.useFileScale = true;
    }

    [MenuItem("VR Cricket/Open Bowler 3D Model Drop Folder", false, 23)]
    public static void OpenBowlerModelsFolder()
    {
        EnsureBowlerModelFolderExists();
        Object folderObj = AssetDatabase.LoadAssetAtPath<Object>(BowlerModelsFolder);
        if (folderObj != null)
        {
            Selection.activeObject = folderObj;
            EditorGUIUtility.PingObject(folderObj);
        }
        EditorUtility.RevealInFinder(Path.GetFullPath(BowlerModelsFolder));
    }
}
