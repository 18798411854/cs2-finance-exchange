// Batch-mode entry point for turning the generated .obj into a CS2-ready prefab.
//
// Run (no Unity GUI needed):
//   Unity.exe -batchmode -quit -projectPath <unity project> \
//             -executeMethod BuildExchangePrefab.Build -logFile -
//
// What it does, in order:
//   1. imports Assets/Mesh/ExchangeTradingCenter.obj (ModelImporter, scale 1, metres),
//   2. creates three placeholder materials (Base / Body / Dome),
//   3. builds the GameObject hierarchy with the origin at the BOTTOM CENTRE,
//   4. saves it as Assets/Prefabs/ExchangeTradingCenter.prefab,
//   5. prints machine-readable RESULT lines that the .cmd wrapper parses.
//
// Keep this file ASCII-only: Unity batch-mode logs get pasted into consoles with
// unpredictable code pages, and a mojibake line here has burned us before.
//
// NOTE: this script only PREPARES the asset. It does not touch the mod's C# code.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildExchangePrefab
{
    private const string MeshFolder = "Assets/Mesh";
    private const string MaterialsFolder = "Assets/Materials";
    private const string PrefabsFolder = "Assets/Prefabs";
    private const string ModelPath = MeshFolder + "/ExchangeTradingCenter.obj";
    private const string PrefabPath = PrefabsFolder + "/ExchangeTradingCenter.prefab";

    // The prefab name must match ExchangeBuildingPrefabs / BuildingCatalog.kPrefabName.
    private const string PrefabName = "ExchangeTradingCenter";

    public static void Build()
    {
        int exitCode = 0;
        try
        {
            Log("=== BuildExchangePrefab start ===");
            Log("project: " + Directory.GetCurrentDirectory());

            EnsureFolder(MaterialsFolder);
            EnsureFolder(PrefabsFolder);

            if (!File.Exists(ModelPath))
            {
                Fail("model not found: " + ModelPath);
                exitCode = 2;
            }
            else
            {
                AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport);

                GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
                if (model == null)
                {
                    Fail("could not import the model (is it a valid .obj?)");
                    exitCode = 3;
                }
                else
                {
                    ConfigureImporter();

                    Material baseMat = CreateMaterial("ExchangeTradingCenter_Base", new Color(0.62f, 0.62f, 0.64f));
                    Material bodyMat = CreateMaterial("ExchangeTradingCenter_Body", new Color(0.20f, 0.32f, 0.46f));
                    Material domeMat = CreateMaterial("ExchangeTradingCenter_Dome", new Color(0.72f, 0.70f, 0.52f));

                    GameObject root = new GameObject(PrefabName);
                    GameObject instance = (GameObject)UnityEngine.Object.Instantiate(model);
                    instance.name = "Mesh";
                    instance.transform.SetParent(root.transform, false);
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.identity;
                    instance.transform.localScale = Vector3.one;

                    ApplyMaterials(instance, baseMat, bodyMat, domeMat);

                    // Report the measured bounds so the log proves the scale/origin.
                    Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();
                    if (renderers.Length == 0)
                    {
                        Fail("the model has no renderer (nothing would show in game)");
                        exitCode = 4;
                    }
                    else
                    {
                        Bounds bounds = renderers[0].bounds;
                        for (int i = 1; i < renderers.Length; i++)
                        {
                            bounds.Encapsulate(renderers[i].bounds);
                        }

                        Log("bounds size  : " + bounds.size.x.ToString("0.00") + " x " + bounds.size.y.ToString("0.00") + " x " + bounds.size.z.ToString("0.00") + " m");
                        Log("bounds centre: " + bounds.center.ToString("0.00"));
                        if (Math.Abs(bounds.min.y) > 0.5f)
                        {
                            Warn("bottom is not at y=0 (min.y=" + bounds.min.y.ToString("0.00") + "); the building may float or sink");
                        }

                        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                        UnityEngine.Object.DestroyImmediate(root);
                        AssetDatabase.SaveAssets();
                        AssetDatabase.Refresh();

                        if (!File.Exists(PrefabPath))
                        {
                            Fail("prefab was not written: " + PrefabPath);
                            exitCode = 5;
                        }
                        else
                        {
                            Log("PREFAB_OK " + PrefabPath);
                            Log("=== BuildExchangePrefab done ===");
                        }
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Fail("exception: " + exception.GetType().Name + ": " + exception.Message);
            Log(exception.StackTrace);
            exitCode = 1;
        }

        if (Application.isBatchMode)
        {
            EditorApplication.Exit(exitCode);
        }
        else if (exitCode != 0)
        {
            throw new Exception("BuildExchangePrefab failed with code " + exitCode);
        }
    }

    private static void ConfigureImporter()
    {
        ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
        {
            Warn("no ModelImporter for " + ModelPath + " (skipping import settings)");
            return;
        }

        // The generator already emits metres, Y-up, origin at the bottom centre.
        importer.globalScale = 1f;
        importer.useFileScale = false;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.None;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();
        Log("importer configured: scale=1, no file scale, normals imported");
    }

    private static Material CreateMaterial(string name, Color color)
    {
        string path = MaterialsFolder + "/" + name + ".mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            return existing;
        }

        // Standard shader is deliberately used here: this is a placeholder that only
        // has to survive the import. Swap it for the CS2/Colossal shaders in the GUI
        // if the packaged look is wrong (see docs/UNITY-RUN.md).
        Shader shader = Shader.Find("Standard");
        if (shader == null)
        {
            shader = Shader.Find("Diffuse");
        }

        Material material = new Material(shader);
        material.name = name;
        material.color = color;
        AssetDatabase.CreateAsset(material, path);
        Log("material created: " + path);
        return material;
    }

    private static void ApplyMaterials(GameObject instance, Material baseMat, Material bodyMat, Material domeMat)
    {
        MeshRenderer[] renderers = instance.GetComponentsInChildren<MeshRenderer>();
        if (renderers.Length == 0)
        {
            return;
        }

        // The .obj has three material groups (Base / Body / Dome) in that order, so the
        // renderer either has three sub-meshes (assign in order) or one (assign the body).
        for (int r = 0; r < renderers.Length; r++)
        {
            Material[] slots = renderers[r].sharedMaterials;
            List<Material> replacement = new List<Material>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (i == 0)
                {
                    replacement.Add(baseMat);
                }
                else if (i == 1)
                {
                    replacement.Add(bodyMat);
                }
                else if (i == 2)
                {
                    replacement.Add(domeMat);
                }
                else
                {
                    replacement.Add(bodyMat);
                }
            }

            if (replacement.Count == 0)
            {
                replacement.Add(bodyMat);
            }

            renderers[r].sharedMaterials = replacement.ToArray();
        }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
        {
            return;
        }

        string parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
        {
            parent = parent.Replace('\\', '/');
            EnsureFolder(parent);
        }

        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    private static void Log(string message)
    {
        Debug.Log("[EXCHANGE] " + message);
        Console.WriteLine("[EXCHANGE] " + message);
    }

    private static void Warn(string message)
    {
        Debug.LogWarning("[EXCHANGE] " + message);
        Console.WriteLine("[EXCHANGE] WARN " + message);
    }

    private static void Fail(string message)
    {
        Debug.LogError("[EXCHANGE] " + message);
        Console.WriteLine("[EXCHANGE] FAIL " + message);
    }
}
