#nullable enable
using System;
using System.Linq;
using OpenTK.Mathematics;

namespace AnimeStudio.GUI.Viewer
{
    using Vector3 = OpenTK.Mathematics.Vector3;

    /// <summary>
    /// Linear blend skinning as Unity does it: each vertex is the weighted sum of (bind pose × bone world) applied to its
    /// bind-space position, for up to four bones. The bind poses are converted by ModelConverter into the same mirrored
    /// space as the frames; AnimeStudio's Matrix4x4 then reads directly as a row-vector matrix.
    /// </summary>
    internal static class ViewerSkinning
    {
        /// <summary>A bind pose (or other AnimeStudio matrix from ModelConverter) as an OpenTK row-vector matrix.</summary>
        internal static Matrix4 ToRowMatrix(Matrix4x4 m) => new(
            m.M00, m.M01, m.M02, m.M03,
            m.M10, m.M11, m.M12, m.M13,
            m.M20, m.M21, m.M22, m.M23,
            m.M30, m.M31, m.M32, m.M33);

        /// <summary>True when a converted mesh carries bones and per-vertex weights.</summary>
        internal static bool IsSkinned(ImportedMesh mesh) =>
            mesh.BoneList is { Count: > 0 } && mesh.VertexList.Any(v => v.Weights is { Length: > 0 } w && w.Any(x => x > 0));

        /// <summary>
        /// Four bone slots per vertex for GPU skinning, weights normalised to 1. A vertex without usable weights takes the
        /// slot after the last bone (the palette's fallback: the mesh's own frame).
        /// </summary>
        internal static (int[] Indices, float[] Weights) Influences(ImportedMesh source)
        {
            var count = source.VertexList.Count;
            var bones = source.BoneList.Count;
            var indices = new int[count * 4];
            var weights = new float[count * 4];
            for (var v = 0; v < count; v++)
            {
                var vertex = source.VertexList[v];
                var slot = 0;
                var total = 0f;
                if (vertex.BoneIndices != null && vertex.Weights != null)
                    for (var i = 0; i < Math.Min(vertex.BoneIndices.Length, vertex.Weights.Length) && slot < 4; i++)
                    {
                        if (vertex.Weights[i] <= 0 || vertex.BoneIndices[i] < 0 || vertex.BoneIndices[i] >= bones)
                            continue;
                        indices[v * 4 + slot] = vertex.BoneIndices[i];
                        weights[v * 4 + slot] = vertex.Weights[i];
                        total += vertex.Weights[i];
                        slot++;
                    }
                if (total <= 0)
                {
                    indices[v * 4] = bones;
                    weights[v * 4] = 1;
                    continue;
                }
                for (var i = 0; i < slot; i++)
                    weights[v * 4 + i] /= total;
            }
            return (indices, weights);
        }

        /// <summary>
        /// Writes the skinned positions and normals of a mesh's vertices (in world space) into an interleaved vertex array.
        /// <paramref name="skin"/> holds bind pose × bone world per bone; <paramref name="fallback"/> is used for vertices
        /// without weights.
        /// </summary>
        internal static void Apply(ImportedMesh source, Matrix4[] skin, Matrix4 fallback, float[] vertices)
        {
            for (var v = 0; v < source.VertexList.Count; v++)
            {
                var vertex = source.VertexList[v];
                var blend = new Matrix4();
                var total = 0f;
                var indices = vertex.BoneIndices;
                var weights = vertex.Weights;
                if (indices != null && weights != null)
                    for (var i = 0; i < Math.Min(indices.Length, weights.Length); i++)
                    {
                        if (weights[i] <= 0 || indices[i] < 0 || indices[i] >= skin.Length)
                            continue;
                        blend += skin[indices[i]] * weights[i];
                        total += weights[i];
                    }
                if (total <= 0)
                    blend = fallback;
                else if (Math.Abs(total - 1) > 1e-4f)
                    blend *= 1 / total;
                var position = Vector3.TransformPosition(new Vector3(vertex.Vertex.X, vertex.Vertex.Y, vertex.Vertex.Z), blend);
                var normal = Vector3.TransformNormal(new Vector3(vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z), blend);
                if (normal.LengthSquared > 0)
                    normal.Normalize();
                var o = v * ViewerMesh.Stride;
                vertices[o] = position.X;
                vertices[o + 1] = position.Y;
                vertices[o + 2] = position.Z;
                vertices[o + 3] = normal.X;
                vertices[o + 4] = normal.Y;
                vertices[o + 5] = normal.Z;
            }
        }
    }
}
