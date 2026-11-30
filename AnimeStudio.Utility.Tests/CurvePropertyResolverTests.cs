using System.Runtime.CompilerServices;
using AnimeStudio;
using SevenZip;

static class CurvePropertyResolverTests
{
    public static void Run()
    {
        TestTypeTreePathEnumeration();
        TestScriptCurves();
        TestEngineCurves();
        TestParticleSystem();
        TestLineAndTrailRenderer();
        TestConstraints();
        TestUnchangedCustomTypes();
        TestCrcLookupCache();
        Console.WriteLine("Curve attribute resolver synthetic tests passed.");
    }

    private static uint Crc(string path) => CRC.CalculateDigestAscii(path);

    private static TypeTree Tree(params (int Level, string Type, string Name)[] nodes)
    {
        var tree = new TypeTree { m_Nodes = new List<TypeTreeNode>() };
        foreach (var (level, type, name) in nodes)
        {
            var node = new TypeTreeNode(type, name, level, false);
            if (type == "Array")
            {
                node.m_TypeFlags = 1;
            }
            tree.m_Nodes.Add(node);
        }
        return tree;
    }

    private static TypeTree ScriptTree() => Tree(
        (0, "MonoBehaviour", "Base"),
        (1, "PPtr<GameObject>", "m_GameObject"), (2, "int", "m_FileID"), (2, "SInt64", "m_PathID"),
        (1, "UInt8", "m_Enabled"),
        (1, "PPtr<MonoScript>", "m_Script"), (2, "int", "m_FileID"), (2, "SInt64", "m_PathID"),
        (1, "string", "m_Name"), (2, "Array", "Array"), (3, "int", "size"), (3, "char", "data"),
        (1, "float", "m_Speed"),
        (1, "MySettings", "settings"), (2, "float", "gain"), (2, "Vector3f", "offset"), (3, "float", "x"), (3, "float", "y"), (3, "float", "z"),
        (1, "vector", "weights"), (2, "Array", "Array"), (3, "int", "size"), (3, "float", "data"),
        (1, "vector", "points"), (2, "Array", "Array"), (3, "int", "size"), (3, "Point", "data"), (4, "float", "u"), (4, "float", "v"),
        (1, "PPtr<Object>", "target"), (2, "int", "m_FileID"), (2, "SInt64", "m_PathID"),
        (1, "AnimationCurve", "curve"), (2, "vector", "m_Curve"), (3, "Array", "Array"), (4, "int", "size"), (4, "Keyframe", "data"), (5, "float", "value"));

    private static void TestTypeTreePathEnumeration()
    {
        var paths = TypeTreePropertyPaths.Enumerate(ScriptTree().m_Nodes).ToHashSet();
        foreach (var expected in new[] { "m_Enabled", "m_Script", "m_Speed", "settings.gain", "settings.offset.z", "weights.Array.data[0]", "weights.Array.data[31]", "points.Array.data[7].v", "target" })
        {
            Assert(paths.Contains(expected), $"type tree path {expected}");
        }
        Assert(!paths.Contains("m_Name"), "strings are not animatable");
        Assert(!paths.Contains("m_Script.m_FileID"), "PPtr is bound as a whole");
        Assert(!paths.Contains("weights.Array.size"), "array size is not animatable");
        Assert(!paths.Any(p => p.StartsWith("curve", StringComparison.Ordinal)), "AnimationCurve data is not animatable");
    }

    private static void TestScriptCurves()
    {
        var script = (MonoScript)RuntimeHelpers.GetUninitializedObject(typeof(MonoScript));
        script.m_ClassName = "Synthetic";
        var otherScript = (MonoScript)RuntimeHelpers.GetUninitializedObject(typeof(MonoScript));
        var tree = ScriptTree();
        var resolver = new CurvePropertyResolver(new AnimationTypeTreeSource(_ => null, s => ReferenceEquals(s, script) ? tree : null));

        foreach (var path in new[] { "m_Speed", "settings.offset.y", "weights.Array.data[3]", "points.Array.data[2].u", "target", "m_Enabled" })
        {
            AssertEqual(path, AnimationClipConverter.GetScriptAttributeName(resolver, script, Crc(path)), $"script curve {path}");
        }
        var unknown = Crc("notAField");
        AssertEqual("script_" + unknown, AnimationClipConverter.GetScriptAttributeName(resolver, script, unknown), "unknown script CRC falls back");
        AssertEqual("script_" + Crc("m_Speed"), AnimationClipConverter.GetScriptAttributeName(resolver, otherScript, Crc("m_Speed")), "script without type tree falls back");
        AssertEqual("script_" + Crc("m_Speed"), AnimationClipConverter.GetScriptAttributeName(resolver, null!, Crc("m_Speed")), "missing script falls back");
    }

    private static void TestEngineCurves()
    {
        var lightTree = Tree(
            (0, "Light", "Base"),
            (1, "UInt8", "m_Enabled"),
            (1, "ColorRGBA", "m_Color"), (2, "float", "r"), (2, "float", "g"), (2, "float", "b"), (2, "float", "a"),
            (1, "float", "m_Intensity"),
            (1, "ShadowSettings", "m_Shadows"), (2, "float", "m_Strength"));
        var resolver = new CurvePropertyResolver(new AnimationTypeTreeSource(id => id == (int)ClassIDType.Light ? lightTree : null, _ => null));
        foreach (var path in new[] { "m_Color.g", "m_Intensity", "m_Shadows.m_Strength", "m_Enabled" })
        {
            AssertEqual(path, AnimationClipConverter.GetEngineAttributeName(resolver, ClassIDType.Light, Crc(path)), $"engine curve {path}");
        }
        AssertEqual("typetree_" + Crc("m_Range"), AnimationClipConverter.GetEngineAttributeName(resolver, ClassIDType.Light, Crc("m_Range")), "unknown engine CRC falls back");
        AssertEqual("typetree_" + Crc("m_Intensity"), AnimationClipConverter.GetEngineAttributeName(resolver, ClassIDType.Camera, Crc("m_Intensity")), "class without type tree falls back");
    }

    private static CustomCurveResolver CustomResolver(Func<int, TypeTree?>? classProvider = null)
    {
        return new CustomCurveResolver(new CurvePropertyResolver(new AnimationTypeTreeSource(id => classProvider?.Invoke(id)!, _ => null!)));
    }

    private static void AssertCustom(CustomCurveResolver resolver, BindingCustomType type, string path)
    {
        AssertEqual(path, resolver.ToAttributeName(type, Crc(path), ""), $"{type} {path}");
    }

    private static void TestParticleSystem()
    {
        var resolver = CustomResolver();
        foreach (var path in new[]
        {
            "InitialModule.startLifetime.scalar", "InitialModule.startSize.minScalar", "InitialModule.startColor.maxColor.r",
            "InitialModule.startColor.minMaxState", "EmissionModule.rateOverTime.scalar", "EmissionModule.m_Bursts.Array.data[1].countCurve.minScalar",
            "ShapeModule.radius.value", "ShapeModule.arc.speed.scalar", "ColorModule.gradient.minColor.a", "NoiseModule.strength.scalar",
            "TrailModule.colorOverLifetime.maxColor.b", "CustomDataModule.vector1_3.scalar", "ColorModule.enabled", "lengthInSec", "simulationSpeed",
        })
        {
            AssertCustom(resolver, BindingCustomType.ParticleSystem, path);
        }
        AssertEqual("ParticleSystem_" + Crc("NotAModule.value"), resolver.ToAttributeName(BindingCustomType.ParticleSystem, Crc("NotAModule.value"), ""), "unknown ParticleSystem CRC falls back");

        var tree = Tree((0, "ParticleSystem", "Base"), (1, "FutureModule", "FutureModule"), (2, "float", "amount"));
        var withTree = CustomResolver(id => id == (int)ClassIDType.ParticleSystem ? tree : null);
        AssertCustom(withTree, BindingCustomType.ParticleSystem, "FutureModule.amount");
        AssertCustom(withTree, BindingCustomType.ParticleSystem, "InitialModule.startSpeed.scalar");
    }

    private static void TestLineAndTrailRenderer()
    {
        var resolver = CustomResolver();
        foreach (var path in new[]
        {
            "m_Parameters.widthMultiplier", "m_Parameters.colorGradient.key2.a", "m_Parameters.colorGradient.ctime5", "m_Parameters.shadowBias",
            "m_Parameters.startWidth", "m_Parameters.m_StartColor.r", "m_Positions.Array.data[2].z", "m_SortingOrder", "m_Enabled",
        })
        {
            AssertCustom(resolver, BindingCustomType.LineRenderer, path);
        }
        foreach (var path in new[] { "m_Parameters.widthMultiplier", "m_Time", "m_MinVertexDistance", "m_StartWidth", "m_Colors.m_Color[3].g", "m_Parameters.colorGradient.key0.r" })
        {
            AssertCustom(resolver, BindingCustomType.TrailRenderer, path);
        }
        AssertEqual("LineRenderer_" + Crc("m_Bogus"), resolver.ToAttributeName(BindingCustomType.LineRenderer, Crc("m_Bogus"), ""), "unknown LineRenderer CRC falls back");
        AssertEqual("TrailRenderer_" + Crc("m_Bogus"), resolver.ToAttributeName(BindingCustomType.TrailRenderer, Crc("m_Bogus"), ""), "unknown TrailRenderer CRC falls back");
    }

    private static void TestConstraints()
    {
        var resolver = CustomResolver();
        AssertCustom(resolver, BindingCustomType.PositionConstraint, "m_TranslationOffset.y");
        AssertCustom(resolver, BindingCustomType.PositionConstraint, "m_TranslationAtRest.z");
        AssertCustom(resolver, BindingCustomType.PositionConstraint, "m_Sources.Array.data[5].weight");
        AssertCustom(resolver, BindingCustomType.RotationConstraint, "m_RotationOffset.x");
        AssertCustom(resolver, BindingCustomType.ScaleConstraint, "m_ScaleAtRest.y");
        AssertCustom(resolver, BindingCustomType.AimConstraint, "m_AimVector.z");
        AssertCustom(resolver, BindingCustomType.AimConstraint, "m_UpVector.x");
        AssertCustom(resolver, BindingCustomType.AimConstraint, "m_WorldUpVector.y");
        AssertCustom(resolver, BindingCustomType.AimConstraint, "m_IsContraintActive");
        AssertCustom(resolver, BindingCustomType.ParentConstraint, "m_TranslationOffsets.Array.data[2].x");
        AssertCustom(resolver, BindingCustomType.ParentConstraint, "m_RotationOffsets.Array.data[7].z");
        AssertCustom(resolver, BindingCustomType.LookAtConstraint, "m_UseUpObject");
        AssertCustom(resolver, BindingCustomType.LookAtConstraint, "m_Roll");

        // ordinal encoding: low nibble = property, bits 8+ = source/offset index
        AssertEqual("m_Sources.Array.data[3].weight", resolver.ToAttributeName(BindingCustomType.PositionConstraint, (3u << 8) | 12, ""), "position ordinal source weight");
        AssertEqual("m_IsContraintActive", resolver.ToAttributeName(BindingCustomType.PositionConstraint, 10, ""), "position ordinal active");
        AssertEqual("m_Weight", resolver.ToAttributeName(BindingCustomType.RotationConstraint, 3, ""), "rotation ordinal weight");
        AssertEqual("m_ScaleAtRest.x", resolver.ToAttributeName(BindingCustomType.ScaleConstraint, 0, ""), "scale ordinal at rest");
        AssertEqual("m_ScaleOffset.z", resolver.ToAttributeName(BindingCustomType.ScaleConstraint, 6, ""), "scale ordinal offset");
        AssertEqual("m_AffectScalingY", resolver.ToAttributeName(BindingCustomType.ScaleConstraint, 8, ""), "scale ordinal axis");
        AssertEqual("m_Sources.Array.data[1].sourceTransform", resolver.ToAttributeName(BindingCustomType.AimConstraint, (1u << 8) | 6, ""), "aim ordinal source");
        AssertEqual("m_TranslationOffsets.Array.data[2].y", resolver.ToAttributeName(BindingCustomType.ParentConstraint, (2u << 8) | 9, ""), "parent ordinal offset");
        AssertEqual("m_Roll", resolver.ToAttributeName(BindingCustomType.LookAtConstraint, 5, ""), "lookat ordinal roll");
        AssertEqual("unknown_AimConstraint_14", resolver.ToAttributeName(BindingCustomType.AimConstraint, 14, ""), "undecodable aim ordinal falls back");
        var unknown = Crc("m_Nothing") | 0xFu;
        AssertEqual("unknown_LookAtConstraint_" + unknown, resolver.ToAttributeName(BindingCustomType.LookAtConstraint, unknown, ""), "unknown lookat CRC falls back");
    }

    private static void TestUnchangedCustomTypes()
    {
        var resolver = CustomResolver();
        AssertCustom(resolver, BindingCustomType.Light, "m_Intensity");
        AssertCustom(resolver, BindingCustomType.Camera, "field of view");
        AssertCustom(resolver, BindingCustomType.MonoBehaviour, "m_Enabled");
        AssertEqual("m_Sprite", resolver.ToAttributeName(BindingCustomType.SpriteRenderer, 0, ""), "sprite renderer");
        AssertEqual("blendShape.42", resolver.ToAttributeName(BindingCustomType.BlendShape, 42, "path_1"), "blend shape without hierarchy");
    }

    private static void TestCrcLookupCache()
    {
        var calls = 0;
        IEnumerable<string> Factory()
        {
            calls++;
            return new[] { "a.b", "c" };
        }
        var first = CrcReverseLookup.GetOrCreate("test:cache", Factory);
        var second = CrcReverseLookup.GetOrCreate("test:cache", Factory);
        Assert(ReferenceEquals(first, second), "named lookup is cached");
        AssertEqual(1, calls, "path factory runs once");
        Assert(first.TryResolve(Crc("a.b"), out var path) && path == "a.b", "cached lookup resolves");
        var tree = ScriptTree();
        Assert(ReferenceEquals(CrcReverseLookup.ForTypeTree(tree), CrcReverseLookup.ForTypeTree(tree)), "type tree lookup is cached");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"{name}: assertion failed");
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{name}: expected {expected}, actual {actual}");
        }
    }
}
