using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio;
using AnimeStudio.GUI.Viewer;

/// <summary>Viewer logic without a GL context: object-type recognition and CPU skinning of an animated model.</summary>
internal static class ViewerTests
{
    private sealed class Model : IImported
    {
        public ImportedFrame RootFrame { get; init; } = new();
        public List<ImportedMesh> MeshList { get; } = new();
        public List<ImportedMaterial> MaterialList { get; } = new();
        public List<ImportedTexture> TextureList { get; } = new();
        public List<ImportedKeyframedAnimation> AnimationList { get; } = new();
        public List<ImportedMorph> MorphList { get; } = new();
    }

    public static void Run()
    {
        Expect(ViewerCatalog.Classify("P_wpn_lance_0018_01", null, false) == ViewerKind.Weapon, "weapon by name");
        Expect(ViewerCatalog.Classify("P_fxmap_map02_lv010_chess_character_pao_02", null, false) == ViewerKind.Effect, "effect by name");
        Expect(ViewerCatalog.Classify("P_prop_indie_dg017waffles+1_001_02", null, false) == ViewerKind.Prop, "prop by name");
        Expect(ViewerCatalog.Classify("edminf", null, true) == ViewerKind.Character, "protagonist rig");
        Expect(ViewerCatalog.Classify("sweetpie", null, true) == ViewerKind.Character, "an unnamed rigged model is a character");
        Expect(ViewerCatalog.Classify("anything", "assets/beyond/arts/buildings/fac_drill/fac_drill.prefab", false) == ViewerKind.Building, "building by container");
        Expect(ViewerCatalog.CharacterKey("chr_0003_endminf") == "endminf", "character key: " + ViewerCatalog.CharacterKey("chr_0003_endminf"));
        Expect(ViewerCatalog.CharacterKey("chr_0028_wulfa_uimodel") == "wulfa" && ViewerCatalog.CharacterKey("chr_0017_yvonne_deco_1") == "yvonne", "model variant suffixes: " + ViewerCatalog.CharacterKey("chr_0028_wulfa_uimodel"));
        Expect(ViewerCatalog.CharacterKey("npc_lady_hsteacher_a_29") == "lady_hsteacher_a", "npc key: " + ViewerCatalog.CharacterKey("npc_lady_hsteacher_a_29"));

        // One bone, one vertex fully weighted to it; the bone rises 2 units over one second.
        var root = new ImportedFrame { Name = "root", LocalRotation = new Quaternion(0, 0, 0, 1), LocalPosition = new Vector3(0, 0, 0), LocalScale = new Vector3(1, 1, 1) };
        var bone = new ImportedFrame { Name = "bone", LocalRotation = new Quaternion(0, 0, 0, 1), LocalPosition = new Vector3(0, 0, 0), LocalScale = new Vector3(1, 1, 1) };
        root.AddChild(bone);
        var model = new Model { RootFrame = root };
        var identity = new Matrix4x4(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 });
        model.MeshList.Add(new ImportedMesh
        {
            Path = "root",
            Frame = root,
            VertexList = new List<ImportedVertex> { new() { Vertex = new Vector3(1, 0, 0), Normal = new Vector3(0, 1, 0), Weights = new[] { 1f, 0, 0, 0 }, BoneIndices = new[] { 0, 0, 0, 0 }, Color = new AnimeStudio.Color(1, 1, 1, 1) } },
            SubmeshList = new List<ImportedSubmesh> { new() { FaceList = new List<ImportedFace>(), BaseVertex = 0 } },
            BoneList = new List<ImportedBone> { new() { Path = "root/bone", Matrix = identity } },
            hasUV = new bool[8],
        });
        var animation = new ImportedKeyframedAnimation { Name = "rise", TrackList = new List<ImportedAnimationKeyframedTrack>() };
        var track = animation.FindTrack("root/bone");
        track.Translations.Add(new ImportedKeyframe<Vector3>(0, new Vector3(0, 0, 0)));
        track.Translations.Add(new ImportedKeyframe<Vector3>(1, new Vector3(0, 2, 0)));
        model.AnimationList.Add(animation);

        var scene = ViewerScene.FromImported("rig", model);
        Expect(ViewerRenderer.ShaderSources.All(s => s.All(c => c < 128)), "the viewer shaders are ASCII (the GL source length counts characters)");
        var animator = new ViewerAnimator(model, scene, animation) { SkinOnCpu = true };
        Expect(animator.SkinnedMeshes == 1 && animator.AnimatedFrames == 1 && Math.Abs(animator.Duration - 1) < 1e-6, "the rig and its track are found");
        animator.Apply(0.5f);
        var v = scene.Meshes[0].Vertices;
        Expect(Math.Abs(v[0] - 1) < 1e-4 && Math.Abs(v[1] - 1) < 1e-4 && Math.Abs(v[2]) < 1e-4, $"the skinned vertex follows the bone halfway (got {v[0]}, {v[1]}, {v[2]})");
        Console.WriteLine("Viewer logic tests passed.");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException("Viewer: " + message);
    }
}
