// Unity, headless (Unity -batchmode -executeMethod BuildTablet.Build): makes the security tablet's asset bundle from the
// model in Assets/Tablet. make_bundle.ps1 puts this file and the model into a Unity project and runs it.
// The bundle holds one prefab: the tablet at its real size, standing upright with its screen towards -Z, with a box to
// pick it up by. The game makes the inventory icon from it.
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildTablet
{
    private const string Folder = "Assets/Tablet", Model = Folder + "/rugged_tablet_3d_model.fbx", Prefab = Folder + "/item_spec_hideoutsiege_tablet.prefab";
    public const string BundleName = "assets/hideoutsiege/item_spec_tablet.bundle";
    // How wide the tablet is, in metres.
    private const float Width = .27f;

    public static void Build()
    {
        try { Make(); }
        catch (Exception e) { Debug.LogError("TABLET FAILED " + e); EditorApplication.Exit(1); }
    }

    private static void Make()
    {
        AssetDatabase.Refresh();
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Folder }))
        {
            var texture = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid));
            texture.maxTextureSize = 1024;
            texture.textureCompression = TextureImporterCompression.Compressed;
            texture.SaveAndReimport();
        }
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        if (source == null) throw new Exception("no model at " + Model);

        var root = new GameObject("item_spec_hideoutsiege_tablet");
        var model = (GameObject)UnityEngine.Object.Instantiate(source, root.transform);
        model.name = "model";
        var textures = AssetDatabase.FindAssets("t:Texture2D", new[] { Folder }).Select(g => AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        Renderer screen = null;
        int parts = 0;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>())
        {
            // Each part has its own picture, named for it ("..._part_3_basecolor").
            string part = renderer.name;
            var picture = textures.FirstOrDefault(t => t.name.Contains(part + "_"));
            if (picture == null) throw new Exception("no picture for " + part);
            bool glass = part.EndsWith("part_5");
            var look = new Material(Shader.Find("Standard")) { name = "tablet_" + part, mainTexture = picture };
            look.SetFloat("_Metallic", 0f);
            look.SetFloat("_Glossiness", glass ? .75f : .25f);
            AssetDatabase.CreateAsset(look, Folder + "/tablet_" + part + ".mat");
            renderer.sharedMaterial = look;
            if (glass) screen = renderer;
            parts++;
        }
        if (screen == null) throw new Exception("no screen part (part_5)");

        // Upright, as wide as a real one, its middle at the prefab's middle, its screen towards -Z.
        Bounds Whole() => model.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
        var box = Whole();
        Debug.Log($"TABLET as imported: size {box.size:F3}, screen at {screen.bounds.center:F3}, middle {box.center:F3}");
        // The thin way through it should be Z, the long way X.
        Vector3 s = box.size;
        if (s.y < s.z && s.y < s.x) model.transform.Rotate(90f, 0f, 0f, Space.World);
        else if (s.x < s.z && s.x < s.y) model.transform.Rotate(0f, 90f, 0f, Space.World);
        box = Whole();
        if (box.size.y > box.size.x) model.transform.Rotate(0f, 0f, 90f, Space.World);
        box = Whole();
        if (screen.bounds.center.z > box.center.z) model.transform.Rotate(0f, 180f, 0f, Space.World);
        box = Whole();
        model.transform.localScale *= Width / box.size.x;
        box = Whole();
        model.transform.position -= box.center;
        box = Whole();
        var solid = root.AddComponent<BoxCollider>();
        solid.center = box.center;
        solid.size = box.size;
        Debug.Log($"TABLET in the prefab: {parts} parts, size {box.size:F3}, screen towards {(screen.bounds.center.z < box.center.z ? "-Z" : "+Z")}");

        PrefabUtility.SaveAsPrefabAsset(root, Prefab);
        UnityEngine.Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();

        string output = "Bundles";
        Directory.CreateDirectory(output);
        var manifest = BuildPipeline.BuildAssetBundles(output, new[] { new AssetBundleBuild { assetBundleName = BundleName, assetNames = new[] { Prefab } } },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new Exception("the bundle didn't build");
        Debug.Log("TABLET BUILT " + new FileInfo(Path.Combine(output, BundleName)).Length / 1024 + " KB");
    }
}
