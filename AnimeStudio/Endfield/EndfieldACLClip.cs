using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    /// <summary>
    /// Arknights: Endfield stores skeletal clips in <see cref="AnimClipAclCompressedBuffer"/> instead of the
    /// streamed, dense and constant Unity clips, which stay empty for these clips.
    ///
    /// The buffer holds stock ACL 2.1 <c>compressed_tracks</c> blobs (header version 10, uniformly sampled):
    /// <list type="bullet">
    /// <item><c>TransformBufferData</c>: one qvvf track per Transform in <c>OutputTrackCount</c>.</item>
    /// <item><c>FloatBufferData</c>: one float1f track per non-Transform value binding, in binding order.</item>
    /// <item><c>RootMotionBufferData</c>: a float1f copy of the root curves that the runtime reads for
    /// root-motion extraction. Every binding is already covered by the other two blobs or the constants,
    /// so it is not needed to rebuild the curves.</item>
    /// </list>
    /// <c>TransformSubTrackMasks</c> has three bit planes (position, rotation, scale), each
    /// <c>ceil(OutputTrackCount / 8)</c> bytes long and most significant bit first. The n-th Transform binding
    /// of an attribute reads the n-th set bit of that attribute's plane. Bindings listed in
    /// <c>m_ConstantIndexs</c> take their values from <c>m_ConstantValues</c> in binding order, or from
    /// the value-array delta when the constant list is empty and the curve endpoints agree.
    ///
    /// The clip is exposed as one dense ACL block covering every value binding, so curve index <c>i</c>
    /// is value-array index <c>i</c> and <see cref="AnimationClipBindingConstant.FindBinding"/> resolves it.
    /// </summary>
    public sealed class EndfieldACLClip : ACLClip
    {
        public const uint CompressedTracksTag = 0xAC11AC11;
        public const int TransformStride = 10; // quaternion xyzw, translation xyz, scale xyz

        private const int PositionAttribute = 1;
        private const int RotationAttribute = 2;
        private const int ScaleAttribute = 3;

        private readonly AnimClipAclCompressedBuffer m_Buffer;
        private readonly AnimationClipBindingConstant m_Bindings;
        private readonly List<ValueDelta> m_ValueArrayDelta;
        private readonly uint m_CurveCount;

        public EndfieldACLClip(AnimClipAclCompressedBuffer buffer, AnimationClipBindingConstant bindings, List<ValueDelta> valueArrayDelta)
        {
            m_Buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
            m_Bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            m_ValueArrayDelta = valueArrayDelta;
            m_CurveCount = (uint)CountValueCurves(bindings);
        }

        public override bool IsSet => m_CurveCount > 0 && HasTrackData(m_Buffer);
        public override uint CurveCount => m_CurveCount;

        public byte[] TransformTracks => m_Buffer.TransformBufferData ?? Array.Empty<byte>();
        public byte[] FloatTracks => m_Buffer.FloatBufferData ?? Array.Empty<byte>();

        /// <summary>The clip is built from the AnimationClip's ACL buffer after it has been read.</summary>
        public override void Read(ObjectReader reader) =>
            throw new InvalidOperationException("EndfieldACLClip is built from AnimClipAclCompressedBuffer and is not read from the stream.");

        public static bool HasTrackData(AnimClipAclCompressedBuffer buffer) =>
            buffer != null && (buffer.TransformBufferData?.Length > 0 || buffer.FloatBufferData?.Length > 0);

        /// <summary>
        /// Reads the sample rate stored in an ACL compressed_tracks blob, or 0 when the blob is absent.
        /// Layout: raw_buffer_header {size, hash}, then tag, version, algorithm, track type,
        /// track count, samples per track and sample rate.
        /// </summary>
        public static float ReadSampleRate(byte[] tracks)
        {
            if (tracks == null || tracks.Length == 0)
                return 0f;
            if (tracks.Length < 28 || BinaryPrimitives.ReadUInt32LittleEndian(tracks.AsSpan(8)) != CompressedTracksTag)
                throw new InvalidDataException("Endfield ACL blob does not start with an ACL compressed_tracks header.");
            return BinaryPrimitives.ReadSingleLittleEndian(tracks.AsSpan(24));
        }

        /// <summary>
        /// Lays decompressed ACL samples out as frames of <see cref="CurveCount"/> values in binding order.
        /// </summary>
        /// <param name="transformValues">qvvf samples: <paramref name="transformSampleCount"/> frames of
        /// <c>OutputTrackCount * 10</c> floats (rotation xyzw, translation xyz, scale xyz).</param>
        /// <param name="floatValues">float1f samples: <paramref name="floatSampleCount"/> frames of
        /// <c>FloatCurveCount</c> floats.</param>
        public float[] BuildFrames(float[] transformValues, int transformSampleCount, float[] floatValues, int floatSampleCount, float sampleRate, out float[] times)
        {
            var buffer = m_Buffer;
            var transformTrackCount = (int)buffer.OutputTrackCount;
            var floatTrackCount = (int)buffer.FloatCurveCount;
            transformValues ??= Array.Empty<float>();
            floatValues ??= Array.Empty<float>();

            if (transformSampleCount < 0 || (long)transformSampleCount * transformTrackCount * TransformStride != transformValues.Length)
                throw new InvalidDataException($"Endfield ACL transform samples ({transformValues.Length} floats) do not match {transformSampleCount} frames of {transformTrackCount} tracks.");
            if (floatSampleCount < 0 || (long)floatSampleCount * floatTrackCount != floatValues.Length)
                throw new InvalidDataException($"Endfield ACL float samples ({floatValues.Length} floats) do not match {floatSampleCount} frames of {floatTrackCount} tracks.");
            if (buffer.TransformSubTrackConstantMasks?.Length > 0)
                throw new InvalidDataException("Endfield ACL clip uses TransformSubTrackConstantMasks, whose layout has not been observed in client data.");
            if (!(sampleRate > 0f) || float.IsInfinity(sampleRate))
                throw new InvalidDataException($"Endfield ACL sample rate {sampleRate} is invalid.");

            var plan = BuildPlan(transformTrackCount, floatTrackCount);
            var frameCount = Math.Max(transformSampleCount, floatSampleCount);
            if (frameCount == 0)
                throw new InvalidDataException("Endfield ACL clip has no samples.");

            var curveCount = (int)m_CurveCount;
            var values = new float[checked(frameCount * curveCount)];
            times = new float[frameCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                times[frame] = frame / sampleRate;
                var transformFrame = Math.Min(frame, transformSampleCount - 1) * transformTrackCount * TransformStride;
                var floatFrame = Math.Min(frame, floatSampleCount - 1) * floatTrackCount;
                var output = frame * curveCount;
                foreach (var entry in plan)
                {
                    switch (entry.Source)
                    {
                        case ValueSource.Transform:
                            if (transformSampleCount == 0)
                                throw new InvalidDataException("Endfield ACL clip animates a Transform but has no transform samples.");
                            Array.Copy(transformValues, transformFrame + entry.SourceIndex, values, output + entry.Offset, entry.Dimension);
                            break;
                        case ValueSource.Float:
                            if (floatSampleCount == 0)
                                throw new InvalidDataException("Endfield ACL clip animates a float binding but has no float samples.");
                            values[output + entry.Offset] = floatValues[floatFrame + entry.SourceIndex];
                            break;
                        case ValueSource.Constant:
                            Array.Copy(buffer.m_ConstantValues, entry.SourceIndex, values, output + entry.Offset, entry.Dimension);
                            break;
                        case ValueSource.Default:
                            for (var i = 0; i < entry.Dimension; i++)
                                values[output + entry.Offset + i] = m_ValueArrayDelta[entry.SourceIndex + i].m_Start;
                            break;
                    }
                }
            }
            return values;
        }

        private enum ValueSource { Transform, Float, Constant, Default }

        private readonly record struct PlanEntry(int Offset, int Dimension, ValueSource Source, int SourceIndex);

        private List<PlanEntry> BuildPlan(int transformTrackCount, int floatTrackCount)
        {
            var buffer = m_Buffer;
            var planeLength = (transformTrackCount + 7) / 8;
            var masks = buffer.TransformSubTrackMasks ?? Array.Empty<byte>();
            if (transformTrackCount > 0 && masks.Length < planeLength * 3)
                throw new InvalidDataException($"Endfield ACL sub-track masks hold {masks.Length} bytes; {planeLength * 3} are needed for {transformTrackCount} tracks.");

            var subTracks = new List<int>[3];
            for (var plane = 0; plane < 3; plane++)
            {
                subTracks[plane] = new List<int>();
                for (var track = 0; track < transformTrackCount; track++)
                {
                    if (((masks[plane * planeLength + track / 8] >> (7 - track % 8)) & 1) != 0)
                        subTracks[plane].Add(track);
                }
            }

            var constants = new HashSet<int>();
            foreach (var index in buffer.m_ConstantIndexs ?? Array.Empty<ushort>())
                constants.Add(index);
            var defaults = new HashSet<int>();
            foreach (var index in buffer.m_DefaultIndexs ?? Array.Empty<ushort>())
                defaults.Add(index);
            var constantValues = buffer.m_ConstantValues ?? Array.Empty<float>();

            var plan = new List<PlanEntry>();
            var ordinals = new int[3];
            var floatOrdinal = 0;
            var constantCursor = 0;
            var offset = 0;
            var bindings = m_Bindings.genericBindings;
            for (var bindingIndex = 0; bindingIndex < bindings.Count && offset < m_CurveCount; bindingIndex++)
            {
                var binding = bindings[bindingIndex];
                var dimension = GetDimension(binding);
                var isTransform = binding.typeID == ClassIDType.Transform;
                var plane = isTransform ? (int)binding.attribute - 1 : -1;
                var subTrackOrdinal = 0;
                if (isTransform && plane is >= 0 and < 3)
                    subTrackOrdinal = ordinals[plane]++;

                if (constants.Contains(bindingIndex))
                {
                    // Some clips (seen in Android 1.7.2 bundles) store neither constant values nor value-array endpoints for
                    // their constant bindings (the value array does not cover the curves): the compressed ACL tracks carry them,
                    // at the sub-track the masks already count. A complete value array stays authoritative.
                    if (constantValues.Length == 0 && (m_ValueArrayDelta == null || m_ValueArrayDelta.Count < m_CurveCount) &&
                        (isTransform ? plane is >= 0 and < 3 && subTrackOrdinal < subTracks[plane].Count : floatOrdinal < floatTrackCount))
                    {
                        plan.Add(isTransform
                            ? new PlanEntry(offset, dimension, ValueSource.Transform, subTracks[plane][subTrackOrdinal] * TransformStride + (plane switch { 0 => 4, 1 => 0, _ => 7 }))
                            : new PlanEntry(offset, dimension, ValueSource.Float, floatOrdinal));
                    }
                    else if (constantValues.Length == 0)
                    {
                        if (m_ValueArrayDelta == null || offset + dimension > m_ValueArrayDelta.Count)
                            throw new InvalidDataException($"Endfield ACL constant binding {bindingIndex} (offset {offset}, dimension {dimension}, type {binding.typeID}, attribute {binding.attribute}) has no value-array endpoints: " +
                                $"{m_ValueArrayDelta?.Count ?? 0} endpoints, {m_CurveCount} curves, {bindings.Count} bindings, {constants.Count} constant and {defaults.Count} default bindings, {transformTrackCount} transform and {floatTrackCount} float tracks.");
                        for (var component = 0; component < dimension; component++)
                        {
                            var delta = m_ValueArrayDelta[offset + component];
                            if (!float.IsFinite(delta.m_Start) || delta.m_Start != delta.m_Stop)
                                throw new InvalidDataException($"Endfield ACL constant binding {bindingIndex} has inconsistent value-array endpoints.");
                        }
                        plan.Add(new PlanEntry(offset, dimension, ValueSource.Default, offset));
                    }
                    else
                    {
                        if (constantCursor + dimension > constantValues.Length)
                            throw new InvalidDataException($"Endfield ACL constant values end before binding {bindingIndex}.");
                        plan.Add(new PlanEntry(offset, dimension, ValueSource.Constant, constantCursor));
                        constantCursor += dimension;
                    }
                }
                else if (defaults.Contains(bindingIndex))
                {
                    if (m_ValueArrayDelta == null || offset + dimension > m_ValueArrayDelta.Count)
                        throw new InvalidDataException($"Endfield ACL default binding {bindingIndex} has no value-array start value.");
                    plan.Add(new PlanEntry(offset, dimension, ValueSource.Default, offset));
                }
                else if (isTransform)
                {
                    if (plane is < 0 or >= 3)
                        throw new InvalidDataException($"Endfield ACL binding {bindingIndex} animates Transform attribute {binding.attribute}, which has no ACL sub-track.");
                    if (subTrackOrdinal >= subTracks[plane].Count)
                        throw new InvalidDataException($"Endfield ACL binding {bindingIndex} needs sub-track {subTrackOrdinal} of plane {plane}, which only has {subTracks[plane].Count}.");
                    var track = subTracks[plane][subTrackOrdinal];
                    var component = plane switch { 0 => 4, 1 => 0, _ => 7 };
                    plan.Add(new PlanEntry(offset, dimension, ValueSource.Transform, track * TransformStride + component));
                }
                else
                {
                    if (floatOrdinal >= floatTrackCount)
                        throw new InvalidDataException($"Endfield ACL binding {bindingIndex} needs float track {floatOrdinal}, but FloatCurveCount is {floatTrackCount}.");
                    plan.Add(new PlanEntry(offset, dimension, ValueSource.Float, floatOrdinal));
                }

                if (!isTransform)
                    floatOrdinal++;
                offset += dimension;
            }

            if (constantCursor != constantValues.Length)
                throw new InvalidDataException($"Endfield ACL constant bindings use {constantCursor} of {constantValues.Length} constant values.");
            if (floatOrdinal != floatTrackCount)
                throw new InvalidDataException($"Endfield ACL clip has {floatOrdinal} float bindings but FloatCurveCount is {floatTrackCount}.");
            return plan;
        }

        private static int GetDimension(GenericBinding binding)
        {
            if (binding.typeID != ClassIDType.Transform)
                return 1;
            return binding.attribute switch
            {
                PositionAttribute or ScaleAttribute or 4 => 3,
                RotationAttribute => 4,
                _ => 1,
            };
        }

        /// <summary>
        /// Counts value-array curves. PPtr bindings are not part of the value array; Unity lists them
        /// after the value bindings, so counting stops at the first one.
        /// </summary>
        private static int CountValueCurves(AnimationClipBindingConstant bindings)
        {
            var count = 0;
            if (bindings?.genericBindings == null)
                return 0;
            foreach (var binding in bindings.genericBindings)
            {
                if (binding.isPPtrCurve != 0)
                    break;
                count += GetDimension(binding);
            }
            return count;
        }
    }
}
