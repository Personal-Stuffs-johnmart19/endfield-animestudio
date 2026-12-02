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
        private readonly ViewerHumanoid? _humanoid;
        private readonly ImportedKeyframedAnimation _animation;
        /// <summary>Human bones by the transform path the avatar names them with.</summary>
        private readonly Dictionary<string, ImportedFrame> _humanFrames = new(StringComparer.Ordinal);
        private Dictionary<ImportedFrame, (Quaternion Rotation, Vector3? Position)> _humanPose = new();

        public string Name { get; }
        public float Duration { get; }
        public int AnimatedFrames => _tracks.Count;
        public int SkinnedMeshes => _skinned.Count;
        /// <summary>Human bones posed from muscle curves through the Avatar (0 for generic clips).</summary>
        public int HumanBones => _humanFrames.Count;

        public ViewerAnimator(IImported model, ViewerScene scene, ImportedKeyframedAnimation animation, ViewerHumanoid? humanoid = null)
        {
            _model = model;
            _animation = animation;
            if (humanoid != null && humanoid.HasHumanCurves(animation) && model.RootFrame != null)
            {
                _humanoid = humanoid;
                foreach (var path in humanoid.BonePaths)
                    if ((path.Length == 0 ? model.RootFrame : model.RootFrame.FindFrameByPath(model.RootFrame.Name + "/" + path) ?? model.RootFrame.FindFrameByPath(path)) is { } frame)
                        _humanFrames[path] = frame;
            }
            Name = animation.Name;
            foreach (var track in animation.TrackList)
            {
                if (track.BlendShape != null || track.Path == null || model.RootFrame?.FindFrameByPath(track.Path) is not { } frame)
                    continue;
                if (track.Translations.Count + track.Rotations.Count + track.Scalings.Count > 0)
                    _tracks[frame] = track;
            }
            Duration = animation.TrackList.SelectMany(t => t.Translations.Select(k => k.time).Concat(t.Rotations.Select(k => k.time)).Concat(t.Scalings.Select(k => k.time)))
                .Concat(animation.HumanCurves.Values.SelectMany(c => c.Select(k => k.time)))
                .DefaultIfEmpty(0).Max();
            foreach (var mesh in scene.Meshes)
            {
                if (mesh.Skinned && mesh.Source != null && mesh.BoneFrames != null)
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
            PoseHumanoid(time);
            Matrix4 World(ImportedFrame frame)
            {
                if (worlds.TryGetValue(frame, out var cached))
                    return cached;
                Matrix4 world;
                if (_humanPose.TryGetValue(frame, out var human))
                {
                    // A human bone takes its world rotation from the humanoid pose; its position follows its parent
                    // (except the hips, which take the root motion).
                    var parent = frame.Parent == null ? Matrix4.Identity : World(frame.Parent);
                    var position = human.Position ?? Vector3.TransformPosition(new Vector3(frame.LocalPosition.X, frame.LocalPosition.Y, frame.LocalPosition.Z), parent);
                    world = Matrix4.CreateScale(frame.LocalScale.X, frame.LocalScale.Y, frame.LocalScale.Z) * Matrix4.CreateFromQuaternion(human.Rotation) * Matrix4.CreateTranslation(position);
                }
                else
                {
                    var local = Local(frame, time);
                    world = frame.Parent == null ? local : local * World(frame.Parent);
                }
                worlds[frame] = world;
                return world;
            }
            foreach (var mesh in _rigid)
                mesh.World = World(mesh.Frame!);
            foreach (var mesh in _skinned)
            {
                // The GPU blends the palette; the CPU copy of the skinned vertices is only refreshed on request.
                mesh.Palette = ViewerScene.Palette(mesh.Source!, mesh.BoneFrames!, mesh.Frame, World);
                mesh.PaletteVersion++;
                if (SkinOnCpu)
                    ViewerSkinning.Apply(mesh.Source!, mesh.Palette[..^1], mesh.Palette[^1], mesh.Vertices);
            }
        }

        /// <summary>Also skins the vertices on the CPU (for checks that read them back).</summary>
        public bool SkinOnCpu { get; set; }

        /// <summary>
        /// The humanoid pose in the converted (mirrored) space under the Animator: Unity rotations (x, y, z, w) become
        /// (x, -y, -z, w), positions (x, y, z) become (-x, y, z), then the Animator's world transform applies.
        /// </summary>
        private void PoseHumanoid(float time)
        {
            _humanPose = new Dictionary<ImportedFrame, (Quaternion, Vector3?)>();
            if (_humanoid == null || _model.RootFrame == null)
                return;
            var animatorWorld = ViewerScene.WorldOf(_model.RootFrame);
            var animatorRotation = animatorWorld.ExtractRotation();
            foreach (var (path, (rotation, position)) in _humanoid.Pose(_animation, time))
            {
                if (!_humanFrames.TryGetValue(path, out var frame))
                    continue;
                var mirrored = new Quaternion(rotation.X, -rotation.Y, -rotation.Z, rotation.W);
                Vector3? world = position is { } p ? Vector3.TransformPosition(new Vector3(-p.X, p.Y, p.Z), animatorWorld) : null;
                _humanPose[frame] = (animatorRotation * mirrored, world);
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