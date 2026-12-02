#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace AnimeStudio.GUI.Viewer
{
    using Vector3 = OpenTK.Mathematics.Vector3;
    using Quaternion = OpenTK.Mathematics.Quaternion;

    /// <summary>
    /// Plays a converted animation on a scene built from the same model: samples each frame's translation, rotation and
    /// scale (linear and spherical interpolation), poses the hierarchy, moves rigid meshes with their frames and skins
    /// weighted meshes on the CPU, up to four bones per vertex. A skinned vertex moves with its bones' change from the rest
    /// pose (mesh world × inverse bone rest world × bone world now), so the rest pose is exactly the drawn bind pose even
    /// when the converted root drops transforms the stored bind poses were made under.
    /// </summary>
    internal sealed class ViewerAnimator
    {
        private sealed record Skin(ViewerMesh Mesh, Matrix4 MeshWorld, float[] Rest, ImportedFrame?[] Bones, Matrix4[] FromRest, int[][] Indices, float[][] Weights);

        private readonly Dictionary<ImportedFrame, ImportedAnimationKeyframedTrack> _tracks = new();
        private readonly List<Skin> _skins = new();
        private readonly List<ViewerMesh> _rigid = new();

        public string Name { get; }
        public float Duration { get; }
        public int AnimatedFrames => _tracks.Count;
        public int SkinnedMeshes => _skins.Count;

        public ViewerAnimator(IImported model, ViewerScene scene, ImportedKeyframedAnimation animation)
        {
            Name = animation.Name;
            foreach (var track in animation.TrackList)
            {
                if (track.BlendShape != null || track.Path == null || model.RootFrame?.FindFrameByPath(track.Path) is not { } frame)
                    continue;
                _tracks[frame] = track;
            }
            Duration = animation.TrackList.SelectMany(t => t.Translations.Select(k => k.time).Concat(t.Rotations.Select(k => k.time)).Concat(t.Scalings.Select(k => k.time)))
                .DefaultIfEmpty(0).Max();

            foreach (var mesh in scene.Meshes)
            {
                var source = mesh.Source;
                if (source?.BoneList is { Count: > 0 } bones && source.VertexList.Count == mesh.VertexCount && source.VertexList.Any(v => v.Weights is { Length: > 0 }))
                {
                    var frames = bones.Select(b => b.Path == null ? null : model.RootFrame?.FindFrameByPath(b.Path)).ToArray();
                    // Mesh space to each bone's rest space: the drawn pose (mesh world) undone by the bone's rest world.
                    var fromRest = frames.Select(f => f == null ? Matrix4.Identity : mesh.World * ViewerScene.WorldOf(f).Inverted()).ToArray();
                    _skins.Add(new Skin(mesh, mesh.World, (float[])mesh.Vertices.Clone(), frames, fromRest,
                        source.VertexList.Select(v => v.BoneIndices ?? Array.Empty<int>()).ToArray(),
                        source.VertexList.Select(v => v.Weights ?? Array.Empty<float>()).ToArray()));
                }
                else if (mesh.Frame != null)
                    _rigid.Add(mesh);
            }
        }

        /// <summary>A column-vector (Unity) matrix in OpenTK's row-vector convention.</summary>
        internal static Matrix4 ToRowMatrix(Matrix4x4 m) => new(
            m.M00, m.M10, m.M20, m.M30,
            m.M01, m.M11, m.M21, m.M31,
            m.M02, m.M12, m.M22, m.M32,
            m.M03, m.M13, m.M23, m.M33);

        /// <summary>Poses the scene at a time in seconds (wrapped to the clip). Skinned meshes get new vertices; rigid ones a new world.</summary>
        public void Apply(float time)
        {
            if (Duration > 0)
                time %= Duration;
            var worlds = new Dictionary<ImportedFrame, Matrix4>();
            Matrix4 World(ImportedFrame frame)
            {
                if (worlds.TryGetValue(frame, out var cached))
                    return cached;
                var local = Local(frame, time);
                var world = frame.Parent == null ? local : local * World(frame.Parent);
                worlds[frame] = world;
                return world;
            }

            foreach (var mesh in _rigid)
                mesh.World = World(mesh.Frame!);

            foreach (var skin in _skins)
            {
                var matrices = new Matrix4[skin.Bones.Length];
                for (var b = 0; b < matrices.Length; b++)
                    matrices[b] = skin.Bones[b] is { } bone ? skin.FromRest[b] * World(bone) : skin.MeshWorld;
                var vertices = skin.Mesh.Vertices;
                for (var v = 0; v < skin.Indices.Length; v++)
                {
                    var o = v * ViewerMesh.Stride;
                    var indices = skin.Indices[v];
                    var weights = skin.Weights[v];
                    var blend = new Matrix4();
                    var total = 0f;
                    for (var i = 0; i < Math.Min(indices.Length, weights.Length); i++)
                    {
                        if (weights[i] <= 0 || indices[i] < 0 || indices[i] >= matrices.Length)
                            continue;
                        blend += matrices[indices[i]] * weights[i];
                        total += weights[i];
                    }
                    if (total <= 0)
                        continue;
                    if (Math.Abs(total - 1) > 1e-4f)
                        blend *= 1 / total;
                    var position = Vector3.TransformPosition(new Vector3(skin.Rest[o], skin.Rest[o + 1], skin.Rest[o + 2]), blend);
                    var normal = Vector3.TransformNormal(new Vector3(skin.Rest[o + 3], skin.Rest[o + 4], skin.Rest[o + 5]), blend);
                    if (normal.LengthSquared > 0)
                        normal.Normalize();
                    vertices[o] = position.X;
                    vertices[o + 1] = position.Y;
                    vertices[o + 2] = position.Z;
                    vertices[o + 3] = normal.X;
                    vertices[o + 4] = normal.Y;
                    vertices[o + 5] = normal.Z;
                }
                skin.Mesh.World = Matrix4.Identity;
            }
        }

        private Matrix4 Local(ImportedFrame frame, float time)
        {
            var position = new Vector3(frame.LocalPosition.X, frame.LocalPosition.Y, frame.LocalPosition.Z);
            var rotation = new Quaternion(frame.LocalRotation.X, frame.LocalRotation.Y, frame.LocalRotation.Z, frame.LocalRotation.W);
            var scale = new Vector3(frame.LocalScale.X, frame.LocalScale.Y, frame.LocalScale.Z);
            if (_tracks.TryGetValue(frame, out var track))
            {
                if (track.Translations.Count > 0)
                    position = Sample(track.Translations, time, v => new Vector3(v.X, v.Y, v.Z), Vector3.Lerp);
                if (track.Rotations.Count > 0)
                    rotation = Sample(track.Rotations, time, q => new Quaternion(q.X, q.Y, q.Z, q.W), Quaternion.Slerp);
                if (track.Scalings.Count > 0)
                    scale = Sample(track.Scalings, time, v => new Vector3(v.X, v.Y, v.Z), Vector3.Lerp);
            }
            return Matrix4.CreateScale(scale) * Matrix4.CreateFromQuaternion(rotation) * Matrix4.CreateTranslation(position);
        }

        /// <summary>The keyframed value at a time, interpolated between the two surrounding keys (clamped at the ends).</summary>
        internal static TOut Sample<TIn, TOut>(List<ImportedKeyframe<TIn>> keys, float time, Func<TIn, TOut> convert, Func<TOut, TOut, float, TOut> blend)
        {
            if (time <= keys[0].time)
                return convert(keys[0].value);
            if (time >= keys[^1].time)
                return convert(keys[^1].value);
            int lo = 0, hi = keys.Count - 1;
            while (hi - lo > 1)
            {
                var mid = (lo + hi) / 2;
                if (keys[mid].time <= time)
                    lo = mid;
                else
                    hi = mid;
            }
            var span = keys[hi].time - keys[lo].time;
            var t = span > 0 ? (time - keys[lo].time) / span : 0;
            return blend(convert(keys[lo].value), convert(keys[hi].value), t);
        }
    }
}
