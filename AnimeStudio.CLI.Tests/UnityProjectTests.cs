using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio;
using AnimeStudio.CLI.UnityProject;

internal static class UnityProjectTests
{
    public static void Run()
    {
        TestMd4();
        TestScriptFileIds();
        TestYaml();
        TestShaderStub();
        TestSkeletonFilters();
        TestMultiCollider();
        Console.WriteLine("Unity project fixtures passed");
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidDataException($"{what}: expected {expected}, got {actual}");
    }

    private static void TestMd4()
    {
        Equal("31d6cfe0d16ae931b73c59d7e0c089c0", Convert.ToHexString(UnityProjectIds.Md4.Hash(System.Array.Empty<byte>())).ToLowerInvariant(), "MD4 of empty input");
        Equal("a448017aaf21d8525fc10ae87aa6729d", Convert.ToHexString(UnityProjectIds.Md4.Hash(Encoding.ASCII.GetBytes("abc"))).ToLowerInvariant(), "MD4 of abc");
        Equal("e33b4ddc9c38f2199c3e7b164fcc0536", Convert.ToHexString(UnityProjectIds.Md4.Hash(Encoding.ASCII.GetBytes("12345678901234567890123456789012345678901234567890123456789012345678901234567890"))).ToLowerInvariant(), "MD4 of 80 digits");
    }

    private static void TestScriptFileIds()
    {
        // The fileIDs Unity's own uGUI DLL scripts have in scenes and prefabs.
        Equal(-765806418, UnityProjectIds.ScriptFileId("UnityEngine.UI", "Image"), "Image script fileID");
        Equal(708705254, UnityProjectIds.ScriptFileId("UnityEngine.UI", "Text"), "Text script fileID");
        Equal(1392445389, UnityProjectIds.ScriptFileId("UnityEngine.UI", "Button"), "Button script fileID");
        Equal(UnityProjectIds.AssemblyGuid("Gameplay.Beyond.dll"), UnityProjectIds.AssemblyGuid("Gameplay.Beyond"), "assembly GUID ignores the extension");
        Equal(32, UnityProjectIds.AssetGuid("CAB-x", 5).Length, "GUID length");
    }

    private static TypeTreeValue Scalar(string name, string type, object value) => new(name, type, 1, TypeTreeValueKind.Scalar, value, null);

    private static TypeTreeValue Class(string name, string type, int version, params TypeTreeValue[] fields) =>
        new(name, type, version, TypeTreeValueKind.Class, null, new List<TypeTreeValue>(fields));

    private static TypeTreeValue Seq(string name, params TypeTreeValue[] items) =>
        new(name, "vector", 1, TypeTreeValueKind.Array, null, new List<TypeTreeValue>(items));

    private static void TestYaml()
    {
        var pptr = Class("m_Shader", "PPtr<Shader>", 1, Scalar("m_FileID", "int", 1), Scalar("m_PathID", "SInt64", 77L));
        var root = Class("Base", "Material", 8,
            Scalar("m_ObjectHideFlags", "unsigned int", 0u),
            new TypeTreeValue("m_Name", "string", 1, TypeTreeValueKind.String, "Mat: \"x\"", null),
            pptr,
            Seq("m_Floats", Class("data", "pair", 1, new TypeTreeValue("first", "string", 1, TypeTreeValueKind.String, "_Cutoff", null), Scalar("second", "float", 0.5f))),
            Seq("m_Empty"),
            Class("m_Color", "ColorRGBA", 1, Scalar("r", "float", 1f), Scalar("g", "float", 0f), Scalar("b", "float", 0f), Scalar("a", "float", 1f)),
            Seq("m_Components", Class("data", "ComponentPair", 1, Class("component", "PPtr<Component>", 1, Scalar("m_FileID", "int", 0), Scalar("m_PathID", "SInt64", 4L)))),
            new TypeTreeValue("m_Data", "vector", 1, TypeTreeValueKind.Bytes, new byte[] { 0x0a, 0xff }, null),
            Scalar("m_Enabled", "bool", true),
            Scalar("m_Nan", "float", float.NaN));
        var text = new StringWriter { NewLine = "\n" };
        new UnityYamlWriter(text, p => p.Children[1].AsInt64() == 77 ? new UnityReference(4800000, "abc", 3) : new UnityReference(p.Children[1].AsInt64()))
            .WriteDocument(21, 2100000, root);
        const string expected =
            "--- !u!21 &2100000\nMaterial:\n  serializedVersion: 8\n  m_ObjectHideFlags: 0\n  m_Name: \"Mat: \\\"x\\\"\"\n" +
            "  m_Shader: {fileID: 4800000, guid: abc, type: 3}\n  m_Floats:\n  - _Cutoff: 0.5\n  m_Empty: []\n  m_Color: {r: 1, g: 0, b: 0, a: 1}\n" +
            "  m_Components:\n  - component: {fileID: 4}\n  m_Data: 0aff\n  m_Enabled: 1\n  m_Nan: NaN\n";
        Equal(expected, text.ToString(), "Material YAML");
        Equal("\"1.5\"", UnityYamlWriter.Text("1.5"), "numeric-looking strings are quoted");
        Equal("plain name", UnityYamlWriter.Text("plain name"), "plain strings stay plain");
        Equal("\"中文\"", UnityYamlWriter.Text("中文"), "non-ASCII text is quoted as UTF-8");
    }

    private static void TestShaderStub()
    {
        const string source = "Shader \"HG/Lit\" {\nProperties {\n _BaseMap (\"Base {x}\", 2D) = \"white\" {}\n _BaseColor (\"Color\", Color) = (1,1,1,1)\n}\nSubShader { Pass { Program \"vp\" { } } }\n}";
        var block = UnityShaderStub.PropertiesBlock(source);
        if (block == null || !block.EndsWith("(1,1,1,1)\n}", StringComparison.Ordinal))
            throw new InvalidDataException("Properties block not matched across braces in strings");
    }

    private static TypeTreeValue Vec(string name, params (string Axis, float Value)[] parts) =>
        Class(name, "Vector3f", 1, parts.Select(p => Scalar(p.Axis, "float", p.Value)).ToArray());

    private static void TestMultiCollider()
    {
        var mesh = Class("mesh", "PPtr<Mesh>", 1, Scalar("m_FileID", "int", 1), Scalar("m_PathID", "SInt64", 42L));
        var meshEntry = Class("data", "MeshColliderData", 1, mesh, Vec("position", ("x", 1f), ("y", 2f), ("z", 3f)),
            Class("rotation", "Quaternionf", 1, Scalar("x", "float", 0f), Scalar("y", "float", 0f), Scalar("z", "float", 0f), Scalar("w", "float", 1f)),
            Vec("scale", ("x", 2f), ("y", 2f), ("z", 2f)), Scalar("isTrigger", "bool", false));
        var sphereEntry = Class("data", "SphereColliderData", 1, Scalar("radius", "float", 0.5f), Vec("center", ("x", 0f), ("y", 1f), ("z", 0f)));
        var boxEntry = Class("data", "BoxColliderData", 1, Scalar("unknownShape", "int", 3));
        var collider = Class("Base", "MultiCollider", 2,
            Scalar("m_IsTrigger", "bool", false), Scalar("m_Enabled", "UInt8", (byte)1),
            Seq("m_MeshColliders", meshEntry), Seq("m_BoxColliders", boxEntry), Seq("m_SphereColliders", sphereEntry));
        var result = UnityMultiCollider.Convert(collider, 77, 100, 200, 6, p => p.Children[1].AsInt64() == 42 ? new UnityReference(4300000, "meshguid", 2) : UnityReference.None);
        Equal(2, result.Colliders, "mesh and sphere converted");
        Equal(1, result.Skipped.Count, "the unrecognised box entry is reported");
        Equal(true, result.Yaml.Contains("m_Mesh: {fileID: 4300000, guid: meshguid, type: 2}") && result.Yaml.Contains("SphereCollider:") &&
            result.Yaml.Contains("m_Radius: 0.5") && result.Yaml.Contains("m_Father: {fileID: 200}") && result.Yaml.Contains("m_LocalPosition: {x: 1, y: 2, z: 3}") &&
            result.Yaml.Contains("m_Layer: 6"), "collider documents");
        Equal(UnityMultiCollider.Id(77, 1, 1), UnityMultiCollider.Id(77, 1, 1), "stable fileIDs");
    }
    private static void TestSkeletonFilters()
    {
        Equal(true, UnityProjectSkeleton.IsEditorProvided("UnityEngine.CoreModule.dll"), "engine module");
        Equal(true, UnityProjectSkeleton.IsEditorProvided("mscorlib.dll"), "mscorlib");
        Equal(false, UnityProjectSkeleton.IsEditorProvided("UnityEngine.UI.dll"), "uGUI is a plugin");
        Equal(false, UnityProjectSkeleton.IsEditorProvided("Gameplay.Beyond.dll"), "game assembly");
        Equal(false, UnityProjectSkeleton.IsEditorProvided("UnityEngine.HGGraphicsModule.dll"), "HyperGryph module without an install");
        Equal(false, UnityProjectSkeleton.IsEditorProvided("UnityEngine.HGGraphicsModule.dll", new HashSet<string> { "UnityEngine.CoreModule" }), "HyperGryph module with an install");
        Equal(true, UnityProjectSkeleton.IsEditorProvided("UnityEngine.CoreModule.dll", new HashSet<string> { "UnityEngine.CoreModule" }), "stock module with an install");
        Equal("2021.3.34f1", UnityProjectSkeleton.EditorVersion("2021.3.34f5"), "editor version");
        Equal("a_b", UnityProjectWriter.SafeName("a/b"), "safe name");
    }
}
