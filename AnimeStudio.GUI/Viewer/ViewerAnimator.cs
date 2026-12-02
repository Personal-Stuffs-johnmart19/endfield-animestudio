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
    /// weighted meshes as Unity does (bind pose × animated bone world, up to four bones per vertex).
    /// </summary>
    internal sealed class ViewerAnimator
    {
        private readonly IImported _model;
        private readonly Dictionary<ImportedFrame, ImportedAnimationKeyframedTrack> _tracks = new();
        private readonly List<ViewerMesh> _skinned = new();
        private readonly List<ViewerMesh> _rigid = new();

        public string Name { get; }
        public float Duration { get; }
        public int AnimatedFrames => _tracks.Count;
        public int SkinnedMeshes => _skinned.Count;

        public ViewerAnimator(IImported model, ViewerScene scene, ImportedKeyframedAnimation animation)
        {
            _model = model;
            Name = animation.Name;
            foreach (var track in animation.TrackList)
            {
                if (track.BlendShape != null || track.Path == null || model.RootFrame?.FindFrameByPath(track.Path) is not { } frame)
                    continue;
                if (track.Translations.Count + track.Rotations.Count + track.Scalings.Count > 0)
                    _tracks[frame] = track;
            }
            Duration = animation.TrackList.SelectMany(t => t.Translations.Select(k => k.time).Concat(t.Rotations.Select(k => k.time)).Concat(t.Scalings.Select(k => k.time)))
                .DefaultIfEmpty(0).Max();
            foreach (var mesh in scene.Meshes)
            {
                if (mesh.Skinned && mesh.Source != null)
                    _skinned.Add(mesh);
                else if (mesh.Frame != null)
                    _rigid.Add(mesh);
            }
        }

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
            foreach (var mesh in _skinned)
            {
                var fallback = mesh.Frame == null ? Matrix4.Identity : World(mesh.Frame);
                ViewerSkinning.Apply(mesh.Source!, ViewerScene.SkinMatrices(_model.RootFrame, mesh.Source!, World), fallback, mesh.Vertices);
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