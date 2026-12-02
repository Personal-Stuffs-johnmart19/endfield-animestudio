using System.Globalization;
using System.Text.Json;
using ACLLibs;
using AnimeStudio;

static class EndfieldAclClipTests
{
    // Optional real-data check: a directory of AnimationClip JSON files exported by
    // AnimeStudio.CLI --game ArknightsEndfield --types AnimationClip --export_type JSON.
    // Game data is never committed; the check is skipped when the variable is unset.
    private const string SampleDirectoryVariable = "ANIMESTUDIO_ENDFIELD_ANIMCLIP_JSON_DIR";

    public static void Run()
    {
        TestSyntheticLayout();
        TestConstantsFromValueArray();
        TestConstantsFromAclTracks();
        TestFramesClampShorterBlob();
        TestFailsClosed();
        TestStandaloneTracksHeaderValidation();
        TestYamlFloatsIgnoreCulture();
        TestSpriteAtlasReassignment();
        TestRealSamples();
        Console.WriteLine("Endfield ACL clip tests passed.");
    }

    private static GenericBinding Bind(ClassIDType type, uint attribute, uint path = 0, byte customType = 0) =>
        new() { typeID = type, attribute = attribute, path = path, customType = customType };

    // Two bones. Bone 0 position is constant; bone 1 has the only scale curve; two Animator floats.
    private static (AnimClipAclCompressedBuffer Buffer, AnimationClipBindingConstant Bindings) SyntheticClip()
    {
        var bindings = new AnimationClipBindingConstant
        {
            genericBindings =
            [
                Bind(ClassIDType.Transform, 1, 10), Bind(ClassIDType.Transform, 1, 11),
                Bind(ClassIDType.Transform, 2, 10), Bind(ClassIDType.Transform, 2, 11),
                Bind(ClassIDType.Transform, 3, 11),
                Bind(ClassIDType.Animator, 0, 0, 8), Bind(ClassIDType.Animator, 1, 0, 8),
            ],
            pptrCurveMapping = [],
        };
        var buffer = new AnimClipAclCompressedBuffer
        {
            TransformBufferData = [1],
            FloatBufferData = [1],
            RootMotionBufferData = [],
            // planes: position {0,1}, rotation {0,1}, scale {1}; MSB first
            TransformSubTrackMasks = [0b1100_0000, 0b1100_0000, 0b0100_0000],
            TransformSubTrackConstantMasks = [],
            OutputTrackCount = 2,
            RootPosIndex = ushort.MaxValue,
            RootRotIndex = ushort.MaxValue,
            RootScaleIndex = ushort.MaxValue,
            FloatCurveCount = 2,
            m_DefaultIndexs = [],
            m_ConstantIndexs = [0],
            m_ConstantValues = [7f, 8f, 9f],
        };
        return (buffer, bindings);
    }

    private static float[] TransformSamples(int frames)
    {
        var values = new float[frames * 2 * EndfieldACLClip.TransformStride];
        for (var f = 0; f < frames; f++)
            for (var t = 0; t < 2; t++)
                for (var c = 0; c < EndfieldACLClip.TransformStride; c++)
                    values[(f * 2 + t) * EndfieldACLClip.TransformStride + c] = 1000 * f + 100 * t + c;
        return values;
    }

    private static void TestSyntheticLayout()
    {
        var (buffer, bindings) = SyntheticClip();
        var clip = new EndfieldACLClip(buffer, bindings, null);
        Expect(clip.IsSet, "synthetic clip is set");
        Expect(clip.CurveCount == 3 + 3 + 4 + 4 + 3 + 2, $"curve count {clip.CurveCount}");

        var values = clip.BuildFrames(TransformSamples(2), 2, [0.5f, 0.25f, 1.5f, 1.25f], 2, 30f, out var times);
        Expect(times.Length == 2 && times[1] == 1f / 30f, "times");
        var frame1 = values.AsSpan((int)clip.CurveCount, (int)clip.CurveCount).ToArray();
        float[] expected =
        [
            7, 8, 9,                          // bone 0 position: constant
            1104, 1105, 1106,                 // bone 1 translation
            1000, 1001, 1002, 1003,           // bone 0 rotation
            1100, 1101, 1102, 1103,           // bone 1 rotation
            1107, 1108, 1109,                 // bone 1 scale
            1.5f, 1.25f,                      // Animator floats
        ];
        Expect(frame1.SequenceEqual(expected), "frame layout: " + string.Join(",", frame1));
        Expect(bindings.FindBinding(17).typeID == ClassIDType.Animator, "curve index resolves to binding");
    }

    // Android 1.7.2 clips mark bindings constant but store neither constant values nor value-array endpoints;
    // the compressed ACL track at the binding's sub-track holds the value.
    private static void TestConstantsFromAclTracks()
    {
        var (buffer, bindings) = SyntheticClip();
        buffer.m_ConstantValues = [];
        var clip = new EndfieldACLClip(buffer, bindings, null);
        var values = clip.BuildFrames(TransformSamples(2), 2, [0, 1, 2, 3], 2, 60, out _);
        Expect(values.AsSpan((int)clip.CurveCount, 6).SequenceEqual([1004f, 1005f, 1006f, 1104f, 1105f, 1106f]), "constant position read from its ACL track");
    }

    private static void TestFramesClampShorterBlob()
    {
        var (buffer, bindings) = SyntheticClip();
        var clip = new EndfieldACLClip(buffer, bindings, null);
        // ACL stores 99 transform samples and 98 float samples for some live clips.
        var values = clip.BuildFrames(TransformSamples(3), 3, [0.5f, 0.25f, 1.5f, 1.25f], 2, 60f, out var times);
        Expect(times.Length == 3, "longer blob sets the frame count");
        Expect(values[2 * (int)clip.CurveCount + 17] == 1.5f, "shorter blob holds its last sample");
    }

    private static void TestConstantsFromValueArray()
    {
        var (buffer, bindings) = SyntheticClip();
        buffer.m_ConstantValues = [];
        // A complete value array (one entry per curve, as in PC clips) is authoritative for constants.
        var delta = new List<ValueDelta> { new(7, 7), new(8, 8), new(9, 9) };
        delta.AddRange(Enumerable.Repeat(new ValueDelta(0, 0), 16));
        var clip = new EndfieldACLClip(buffer, bindings, delta);
        var values = clip.BuildFrames(TransformSamples(2), 2, [0, 1, 2, 3], 2, 60, out _);
        Expect(values.AsSpan(0, 6).SequenceEqual([7f, 8f, 9f, 104f, 105f, 106f]), "constant position before animated position");
        Expect(values.AsSpan((int)clip.CurveCount, 6).SequenceEqual([7f, 8f, 9f, 1104f, 1105f, 1106f]), "constant position in the second frame");

        delta[1] = new(8, 9);
        ExpectInvalid(() => clip.BuildFrames(TransformSamples(1), 1, [0, 1], 1, 60, out _), "unequal constant endpoints");
    }

    private static void TestFailsClosed()
    {
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            buffer.TransformSubTrackMasks = [0xff];
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 1, [0, 0], 1, 60, out _);
        }, "short sub-track masks");
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            buffer.m_ConstantValues = [1, 2, 3, 4];
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 1, [0, 0], 1, 60, out _);
        }, "unused constant values");
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            bindings.genericBindings.Insert(5, Bind(ClassIDType.Transform, 4));
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 1, [0, 0], 1, 60, out _);
        }, "animated Euler binding has no ACL sub-track");
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 2, [0, 0], 1, 60, out _);
        }, "sample count mismatch");
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            buffer.FloatCurveCount = 3;
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 1, [0, 0, 0], 1, 60, out _);
        }, "float binding count mismatch");
        ExpectInvalid(() =>
        {
            var (buffer, bindings) = SyntheticClip();
            buffer.TransformSubTrackConstantMasks = [1];
            new EndfieldACLClip(buffer, bindings, null).BuildFrames(TransformSamples(1), 1, [0, 0], 1, 60, out _);
        }, "unobserved constant sub-track masks");
    }

    private static void TestStandaloneTracksHeaderValidation()
    {
        DBACL.DecompressStandaloneTracks([], true, out var none, out var noneSamples);
        Expect(none.Length == 0 && noneSamples == 0, "empty blob decodes to nothing");

        var blob = new byte[64];
        BitConverter.TryWriteBytes(blob.AsSpan(0), 64u);
        ExpectInvalid(() => DBACL.DecompressStandaloneTracks(blob, true, out _, out _), "bad tag");
        BitConverter.TryWriteBytes(blob.AsSpan(8), EndfieldACLClip.CompressedTracksTag);
        BitConverter.TryWriteBytes(blob.AsSpan(12), (ushort)10);
        blob[15] = 0;
        ExpectInvalid(() => DBACL.DecompressStandaloneTracks(blob, true, out _, out _), "scalar blob passed as transform");
        BitConverter.TryWriteBytes(blob.AsSpan(0), 65u);
        ExpectInvalid(() => DBACL.DecompressStandaloneTracks(blob, false, out _, out _), "declared size past buffer");
        BitConverter.TryWriteBytes(blob.AsSpan(0), 64u);
        BitConverter.TryWriteBytes(blob.AsSpan(12), (ushort)100);
        ExpectInvalid(() => DBACL.DecompressStandaloneTracks(blob, false, out _, out _), "HoYo-patched version is not stock ACL");
        ExpectInvalid(() => EndfieldACLClip.ReadSampleRate([1, 2, 3]), "truncated sample-rate header");
    }

    private static void TestYamlFloatsIgnoreCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            var writer = new StringWriter(CultureInfo.CurrentCulture);
            new Emitter(writer, false).Write(2.2833333f).Write(' ').Write(-0.5);
            Expect(writer.ToString() == "2.2833333 -0.5", "YAML floats use '.' under ru-RU: " + writer);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void TestSpriteAtlasReassignment()
    {
        Expect(AssetsManager.ShouldReplaceSpriteAtlas(true, true), "loaded variant atlas is replaced");
        Expect(!AssetsManager.ShouldReplaceSpriteAtlas(true, false), "loaded original atlas is kept");
        Expect(!AssetsManager.ShouldReplaceSpriteAtlas(false, false), "unloaded atlas reference is kept");
    }

    private static void TestRealSamples()
    {
        var directory = Environment.GetEnvironmentVariable(SampleDirectoryVariable);
        if (string.IsNullOrEmpty(directory))
        {
            Console.WriteLine($"Endfield ACL real-sample check skipped ({SampleDirectoryVariable} is unset).");
            return;
        }

        int clips = 0, curves = 0, mismatched = 0;
        double worst = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            if (!root.TryGetProperty("m_AclCompressedBuffer", out var acl))
                continue;
            var buffer = new AnimClipAclCompressedBuffer
            {
                TransformBufferData = acl.GetProperty("TransformBufferData").GetBytesFromBase64(),
                RootMotionBufferData = acl.GetProperty("RootMotionBufferData").GetBytesFromBase64(),
                FloatBufferData = acl.GetProperty("FloatBufferData").GetBytesFromBase64(),
                TransformSubTrackMasks = acl.GetProperty("TransformSubTrackMasks").GetBytesFromBase64(),
                TransformSubTrackConstantMasks = acl.GetProperty("TransformSubTrackConstantMasks").GetBytesFromBase64(),
                OutputTrackCount = acl.GetProperty("OutputTrackCount").GetUInt16(),
                FloatCurveCount = acl.GetProperty("FloatCurveCount").GetUInt16(),
                m_DefaultIndexs = acl.GetProperty("m_DefaultIndexs").EnumerateArray().Select(x => x.GetUInt16()).ToArray(),
                m_ConstantIndexs = acl.GetProperty("m_ConstantIndexs").EnumerateArray().Select(x => x.GetUInt16()).ToArray(),
                m_ConstantValues = acl.GetProperty("m_ConstantValues").EnumerateArray().Select(x => x.GetSingle()).ToArray(),
            };
            if (!EndfieldACLClip.HasTrackData(buffer))
                continue;
            var bindings = new AnimationClipBindingConstant
            {
                genericBindings = root.GetProperty("m_ClipBindingConstant").GetProperty("genericBindings").EnumerateArray()
                    .Select(b => new GenericBinding
                    {
                        path = b.GetProperty("path").GetUInt32(),
                        attribute = b.GetProperty("attribute").GetUInt32(),
                        typeID = Enum.Parse<ClassIDType>(b.GetProperty("typeID").GetString()!),
                        customType = b.GetProperty("customType").GetByte(),
                        isPPtrCurve = b.GetProperty("isPPtrCurve").GetByte(),
                    }).ToList(),
                pptrCurveMapping = [],
            };
            var delta = root.GetProperty("m_MuscleClip").GetProperty("m_ValueArrayDelta").EnumerateArray()
                .Select(d => new ValueDelta(d.GetProperty("m_Start").GetSingle(), d.GetProperty("m_Stop").GetSingle())).ToList();

            var clip = new EndfieldACLClip(buffer, bindings, delta);
            Expect(clip.CurveCount == delta.Count, $"{Path.GetFileName(path)}: {clip.CurveCount} curves vs {delta.Count} value-array entries");
            DBACL.DecompressStandaloneTracks(clip.TransformTracks, true, out var transformValues, out var transformSamples);
            DBACL.DecompressStandaloneTracks(clip.FloatTracks, false, out var floatValues, out var floatSamples);
            var values = clip.BuildFrames(transformValues, transformSamples, floatValues, floatSamples,
                EndfieldACLClip.ReadSampleRate(clip.TransformTracks), out _);

            if (transformSamples != floatSamples)
            {
                // Regression: the combined entry point used to write past its output when the
                // scalar blob was shorter than the transform blob (the CI DLL from run 46519431038 sizes for both).
                var combined = clip.TransformTracks.Concat(new byte[(16 - clip.TransformTracks.Length % 16) % 16]).Concat(clip.FloatTracks).ToArray();
                DBACL.DecompressTracks(combined, new byte[64], out var combinedValues, out var combinedTimes);
                var frames = Math.Max(transformSamples, floatSamples);
                Expect(combinedTimes.Length == frames
                    && combinedValues.Length == frames * (buffer.OutputTrackCount * EndfieldACLClip.TransformStride + buffer.FloatCurveCount),
                    $"{Path.GetFileName(path)}: combined decode sized {combinedValues.Length} values in {combinedTimes.Length} frames");
                mismatched++;
            }

            // The value-array delta records each curve's value at the start of the clip.
            for (var i = 0; i < delta.Count; i++)
            {
                var error = Math.Abs(values[i] - delta[i].m_Start);
                var binding = bindings.FindBinding(i);
                if (binding.typeID == ClassIDType.Transform && binding.attribute == 2)
                {
                    var quaternionStart = i;
                    while (quaternionStart > 0 && bindings.FindBinding(quaternionStart - 1) == binding)
                        quaternionStart--;
                    var negated = Enumerable.Range(quaternionStart, 4).Max(j => Math.Abs(-values[j] - delta[j].m_Start));
                    error = Math.Min(error, negated);
                }
                worst = Math.Max(worst, error);
            }
            clips++;
            curves += delta.Count;
        }
        Expect(clips > 0, $"no Endfield ACL clips found in {directory}");
        Expect(worst < 1e-4, $"first decoded frame differs from m_ValueArrayDelta by {worst}");
        Console.WriteLine($"Endfield ACL real-sample check: {clips} clips ({mismatched} with unequal blob lengths), {curves} curves, worst first-frame error {worst:G3}.");
    }

    private static void ExpectInvalid(Action action, string name)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException($"{name}: expected InvalidDataException");
    }

    private static void Expect(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException(name);
    }
}
