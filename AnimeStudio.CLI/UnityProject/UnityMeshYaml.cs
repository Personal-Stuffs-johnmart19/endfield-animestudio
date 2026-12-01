#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>
    /// Writes a decoded Mesh as a standard Unity 2021 Mesh asset: one interleaved float vertex stream and the original
    /// index buffer and submeshes. Endfield's packed normal/tangent format and collision fields are not understood by a
    /// stock editor, so the mesh is rebuilt from AnimeStudio's decoded arrays instead of copied from its type tree.
    /// </summary>
    internal static class UnityMeshYaml
    {
        public const int ClassId = 43;
        public const long MainFileId = 4300000;

        // Unity 2021 vertex channels and VertexAttributeFormat values.
        private const int Float32 = 0, UNorm8 = 2, SInt32 = 11;

        private sealed record Channel(int Index, int Format, int Dimension, int Size);

        public static bool Write(Mesh mesh, TextWriter writer)
        {
            var count = mesh.m_VertexCount;
            if (count <= 0 || mesh.m_Vertices == null || mesh.m_Vertices.Length < count * 3)
                return false;

            int Dimension(float[]? data) => data == null || data.Length == 0 || data.Length % count != 0 ? 0 : Math.Min(4, data.Length / count);
            var positionDim = Dimension(mesh.m_Vertices);
            var normalDim = Dimension(mesh.m_Normals);
            var tangentDim = Dimension(mesh.m_Tangents);
            var colorDim = Dimension(mesh.m_Colors);
            var uvs = new[] { mesh.m_UV0, mesh.m_UV1, mesh.m_UV2, mesh.m_UV3, mesh.m_UV4, mesh.m_UV5, mesh.m_UV6, mesh.m_UV7 };
            var skinned = mesh.m_Skin is { Count: > 0 } skin && skin.Count == count;

            var channels = new List<Channel> { new(0, Float32, 3, 12) };
            if (normalDim >= 3)
                channels.Add(new Channel(1, Float32, 3, 12));
            if (tangentDim == 4)
                channels.Add(new Channel(2, Float32, 4, 16));
            if (colorDim == 4)
                channels.Add(new Channel(3, UNorm8, 4, 4));
            for (var i = 0; i < uvs.Length; i++)
            {
                var dim = Dimension(uvs[i]);
                if (dim > 0)
                    channels.Add(new Channel(4 + i, Float32, dim, dim * 4));
            }
            if (skinned)
            {
                channels.Add(new Channel(12, Float32, 4, 16));
                channels.Add(new Channel(13, SInt32, 4, 16));
            }
            var stride = channels.Sum(c => c.Size);

            var data = new byte[stride * count];
            for (var v = 0; v < count; v++)
            {
                var offset = v * stride;
                foreach (var channel in channels)
                {
                    var span = data.AsSpan(offset, channel.Size);
                    switch (channel.Index)
                    {
                        case 0: Floats(span, mesh.m_Vertices, v * positionDim, 3); break;
                        case 1: Floats(span, mesh.m_Normals!, v * normalDim, 3); break;
                        case 2: Floats(span, mesh.m_Tangents!, v * 4, 4); break;
                        case 3:
                            for (var c = 0; c < 4; c++)
                                span[c] = (byte)Math.Clamp(MathF.Round(mesh.m_Colors![v * 4 + c] * 255f), 0, 255);
                            break;
                        case 12: Floats(span, mesh.m_Skin![v].weight, 0, 4); break;
                        case 13:
                            for (var c = 0; c < 4; c++)
                                BitConverter.TryWriteBytes(span[(c * 4)..], mesh.m_Skin![v].boneIndex[c]);
                            break;
                        default:
                            var uv = uvs[channel.Index - 4]!;
                            Floats(span, uv, v * channel.Dimension, channel.Dimension);
                            break;
                    }
                    offset += channel.Size;
                }
            }

            var indices = mesh.IndexBuffer ?? Array.Empty<uint>();
            var use16 = mesh.Use16BitIndices;
            var indexBytes = new byte[indices.Length * (use16 ? 2 : 4)];
            for (var i = 0; i < indices.Length; i++)
            {
                if (use16)
                    BitConverter.TryWriteBytes(indexBytes.AsSpan(i * 2), (ushort)indices[i]);
                else
                    BitConverter.TryWriteBytes(indexBytes.AsSpan(i * 4), indices[i]);
            }

            var (min, max) = Bounds(mesh.m_Vertices, positionDim, 0, count);
            var w = new StringBuilder();
            w.Append(UnityYamlWriter.Header);
            w.Append("--- !u!43 &4300000\nMesh:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n");
            w.Append("  m_Name: ").Append(UnityYamlWriter.Text(mesh.m_Name ?? "")).Append('\n');
            w.Append("  serializedVersion: 10\n");
            if (mesh.m_SubMeshes.Count == 0)
                w.Append("  m_SubMeshes: []\n");
            else
            {
                w.Append("  m_SubMeshes:\n");
                foreach (var sub in mesh.m_SubMeshes)
                {
                    var (subMin, subMax) = Bounds(mesh.m_Vertices, positionDim, (int)sub.firstVertex, (int)sub.vertexCount);
                    w.Append("  - serializedVersion: 2\n");
                    w.Append("    firstByte: ").Append(sub.firstByte).Append('\n');
                    w.Append("    indexCount: ").Append(sub.indexCount).Append('\n');
                    w.Append("    topology: ").Append((int)sub.topology).Append('\n');
                    w.Append("    baseVertex: ").Append(sub.baseVertex).Append('\n');
                    w.Append("    firstVertex: ").Append(sub.firstVertex).Append('\n');
                    w.Append("    vertexCount: ").Append(sub.vertexCount).Append('\n');
                    w.Append("    localAABB:\n");
                    AppendAabb(w, "      ", subMin, subMax);
                }
            }
            AppendShapes(w, mesh.m_Shapes);
            AppendList(w, "  m_BindPose", mesh.m_BindPose, (b, m) =>
                b.Append("  - e00: ").Append(F(m.M00)).Append("\n    e01: ").Append(F(m.M01)).Append("\n    e02: ").Append(F(m.M02)).Append("\n    e03: ").Append(F(m.M03))
                 .Append("\n    e10: ").Append(F(m.M10)).Append("\n    e11: ").Append(F(m.M11)).Append("\n    e12: ").Append(F(m.M12)).Append("\n    e13: ").Append(F(m.M13))
                 .Append("\n    e20: ").Append(F(m.M20)).Append("\n    e21: ").Append(F(m.M21)).Append("\n    e22: ").Append(F(m.M22)).Append("\n    e23: ").Append(F(m.M23))
                 .Append("\n    e30: ").Append(F(m.M30)).Append("\n    e31: ").Append(F(m.M31)).Append("\n    e32: ").Append(F(m.M32)).Append("\n    e33: ").Append(F(m.M33)).Append('\n'));
            w.Append("  m_BoneNameHashes: ").Append(Hex(mesh.m_BoneNameHashes?.SelectMany(BitConverter.GetBytes).ToArray())).Append('\n');
            w.Append("  m_RootBoneNameHash: 0\n  m_BonesAABB: []\n  m_VariableBoneCountWeights:\n    m_Data: \n");
            w.Append("  m_MeshCompression: 0\n  m_IsReadable: 1\n  m_KeepVertices: 1\n  m_KeepIndices: 1\n");
            w.Append("  m_IndexFormat: ").Append(use16 ? 0 : 1).Append('\n');
            w.Append("  m_IndexBuffer: ").Append(Hex(indexBytes)).Append('\n');
            w.Append("  m_VertexData:\n    serializedVersion: 3\n    m_VertexCount: ").Append(count).Append("\n    m_Channels:\n");
            var channelOffset = 0;
            for (var index = 0; index < 14; index++)
            {
                var channel = channels.Find(c => c.Index == index);
                w.Append("    - stream: 0\n      offset: ").Append(channel == null ? 0 : channelOffset)
                 .Append("\n      format: ").Append(channel?.Format ?? 0)
                 .Append("\n      dimension: ").Append(channel?.Dimension ?? 0).Append('\n');
                if (channel != null)
                    channelOffset += channel.Size;
            }
            w.Append("    m_DataSize: ").Append(data.Length).Append("\n    _typelessdata: ").Append(Hex(data)).Append('\n');
            w.Append("  m_CompressedMesh:\n    m_Vertices:\n      m_NumItems: 0\n      m_Range: 0\n      m_Start: 0\n      m_Data: \n      m_BitSize: 0\n");
            w.Append("  m_LocalAABB:\n");
            AppendAabb(w, "    ", min, max);
            w.Append("  m_MeshUsageFlags: 0\n  m_BakedConvexCollisionMesh: \n  m_BakedTriangleCollisionMesh: \n");
            w.Append("  m_MeshMetrics[0]: 1\n  m_MeshMetrics[1]: 1\n  m_MeshOptimizationFlags: 1\n");
            w.Append("  m_StreamData:\n    serializedVersion: 2\n    offset: 0\n    size: 0\n    path: \n");
            writer.Write(w.ToString());
            return true;
        }

        private static void AppendShapes(StringBuilder w, BlendShapeData? shapes)
        {
            w.Append("  m_Shapes:\n");
            if (shapes == null)
            {
                w.Append("    vertices: []\n    shapes: []\n    channels: []\n    fullWeights: []\n");
                return;
            }
            AppendList(w, "    vertices", shapes.vertices, (b, v) =>
                b.Append("    - vertex: ").Append(V3(v.vertex)).Append("\n      normal: ").Append(V3(v.normal))
                 .Append("\n      tangent: ").Append(V3(v.tangent)).Append("\n      index: ").Append(v.index).Append('\n'));
            AppendList(w, "    shapes", shapes.shapes, (b, s) =>
                b.Append("    - firstVertex: ").Append(s.firstVertex).Append("\n      vertexCount: ").Append(s.vertexCount)
                 .Append("\n      hasNormals: ").Append(s.hasNormals ? 1 : 0).Append("\n      hasTangents: ").Append(s.hasTangents ? 1 : 0).Append('\n'));
            AppendList(w, "    channels", shapes.channels, (b, c) =>
                b.Append("    - name: ").Append(UnityYamlWriter.Text(c.name ?? "")).Append("\n      nameHash: ").Append(c.nameHash)
                 .Append("\n      frameIndex: ").Append(c.frameIndex).Append("\n      frameCount: ").Append(c.frameCount).Append('\n'));
            AppendList(w, "    fullWeights", shapes.fullWeights, (b, f) => b.Append("    - ").Append(F(f)).Append('\n'));
        }

        private static void AppendList<T>(StringBuilder w, string key, IEnumerable<T>? items, Action<StringBuilder, T> item)
        {
            var list = items?.ToList();
            if (list == null || list.Count == 0)
            {
                w.Append(key).Append(": []\n");
                return;
            }
            w.Append(key).Append(":\n");
            foreach (var value in list)
                item(w, value);
        }

        private static void Floats(Span<byte> target, float[] source, int start, int dimension)
        {
            for (var c = 0; c < dimension; c++)
                BitConverter.TryWriteBytes(target[(c * 4)..], start + c < source.Length ? source[start + c] : 0f);
        }

        private static (Vector3 Min, Vector3 Max) Bounds(float[] positions, int dim, int first, int count)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var any = false;
            for (var v = first; v < first + count && (v + 1) * dim <= positions.Length; v++)
            {
                var x = positions[v * dim];
                var y = positions[v * dim + 1];
                var z = positions[v * dim + 2];
                min = new Vector3(Math.Min(min.X, x), Math.Min(min.Y, y), Math.Min(min.Z, z));
                max = new Vector3(Math.Max(max.X, x), Math.Max(max.Y, y), Math.Max(max.Z, z));
                any = true;
            }
            return any ? (min, max) : (default, default);
        }

        private static void AppendAabb(StringBuilder w, string pad, Vector3 min, Vector3 max)
        {
            var center = new Vector3((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
            var extent = new Vector3((max.X - min.X) / 2, (max.Y - min.Y) / 2, (max.Z - min.Z) / 2);
            w.Append(pad).Append("m_Center: ").Append(V3(center)).Append('\n');
            w.Append(pad).Append("m_Extent: ").Append(V3(extent)).Append('\n');
        }

        private static string V3(Vector3 v) => $"{{x: {F(v.X)}, y: {F(v.Y)}, z: {F(v.Z)}}}";

        private static string F(float value) => UnityYamlWriter.FloatText(value);

        private static string Hex(byte[]? data) => data == null || data.Length == 0 ? "" : Convert.ToHexString(data).ToLowerInvariant();

        internal static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
