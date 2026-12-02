#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.GUI.Viewer
{
    using TkQuaternion = OpenTK.Mathematics.Quaternion;
    using TkVector3 = OpenTK.Mathematics.Vector3;

    /// <summary>
    /// Poses a Mecanim humanoid from its muscle curves, as Unity's Animator does: each human bone's muscles (scaled by the
    /// avatar's limits and signs) become a rotation through the bone's axes (pre-rotation × roll/swing × inverse
    /// post-rotation), chained down the avatar's human skeleton from the hips, which take the root motion. The result is
    /// a global rotation (and the hips' position) per bone, in the avatar's (Unity) space.
    /// </summary>
    internal sealed class ViewerHumanoid
    {
        private const int Root = 7, Muscles = 42, Fingers = 97, FingerCode = 1000;

        /// <summary>Per human bone (BoneType order): the muscle index driving its X (twist), Y and Z axes, or -1.</summary>
        private static readonly int[,] BoneMuscles =
        {
            { -1, -1, -1 },   // Hips
            { 23, 22, 21 },   // LeftUpperLeg: twist, in-out, front-back
            { 31, 30, 29 },   // RightUpperLeg
            { 25, -1, 24 },   // LeftLowerLeg: twist, -, stretch
            { 33, -1, 32 },   // RightLowerLeg
            { 27, -1, 26 },   // LeftFoot: twist, -, up-down
            { 35, -1, 34 },   // RightFoot
            { 2, 1, 0 },      // Spine
            { 5, 4, 3 },      // Chest
            { 8, 7, 6 },      // UpperChest
            { 11, 10, 9 },    // Neck
            { 14, 13, 12 },   // Head
            { -1, 38, 37 },   // LeftShoulder: -, front-back, down-up
            { -1, 47, 46 },   // RightShoulder
            { 41, 40, 39 },   // LeftUpperArm
            { 50, 49, 48 },   // RightUpperArm
            { 43, -1, 42 },   // LeftLowerArm: twist, -, stretch
            { 52, -1, 51 },   // RightLowerArm
            { -1, 45, 44 },   // LeftHand: -, in-out, down-up
            { -1, 54, 53 },   // RightHand
            { -1, -1, 28 },   // LeftToes
            { -1, -1, 36 },   // RightToes
            { -1, 16, 15 },   // LeftEye: -, in-out, down-up
            { -1, 18, 17 },   // RightEye
            { -1, 20, 19 },   // Jaw: -, left-right, close
        };

        private readonly Avatar _avatar;
        private readonly AvatarConstant _constant;
        private readonly Human _human;
        /// <summary>Human skeleton node → the transform path (relative to the Animator) it drives.</summary>
        private readonly string?[] _paths;
        /// <summary>Human skeleton node → (body muscle number, <see cref="FingerCode"/> + finger muscle number, or -1) for its X, Y and Z axes.</summary>
        private readonly int[][] _nodeMuscles;
        private readonly int _hipsNode;

        public ViewerHumanoid(Avatar avatar)
        {
            _avatar = avatar;
            _constant = avatar.m_Avatar;
            _human = _constant.m_Human;
            var nodes = _human.m_Skeleton.m_Node.Count;
            _paths = new string?[nodes];
            for (var n = 0; n < nodes; n++)
            {
                // Skeleton IDs are hashes of the bone's path under the Animator (the avatar's table of strings resolves them).
                var avatarNode = n < _constant.m_HumanSkeletonIndexArray.Length ? _constant.m_HumanSkeletonIndexArray[n] : -1;
                var ids = new[]
                {
                    n < _human.m_Skeleton.m_ID.Length ? _human.m_Skeleton.m_ID[n] : 0u,
                    avatarNode >= 0 && avatarNode < (_constant.m_AvatarSkeleton?.m_ID.Length ?? 0) ? _constant.m_AvatarSkeleton!.m_ID[avatarNode] : 0u,
                    avatarNode >= 0 && avatarNode < (_constant.m_SkeletonNameIDArray?.Length ?? 0) ? _constant.m_SkeletonNameIDArray![avatarNode] : 0u,
                };
                _paths[n] = ids.Where(id => id != 0).Select(avatar.FindBonePath).FirstOrDefault(p => !string.IsNullOrEmpty(p));
            }
            _nodeMuscles = Enumerable.Range(0, nodes).Select(_ => new[] { -1, -1, -1 }).ToArray();
            for (var bone = 0; bone < Math.Min(_human.m_HumanBoneIndex.Length, BoneMuscles.GetLength(0)); bone++)
            {
                var node = _human.m_HumanBoneIndex[bone];
                if (node < 0 || node >= nodes)
                    continue;
                for (var axis = 0; axis < 3; axis++)
                    _nodeMuscles[node][axis] = BoneMuscles[bone, axis];
            }
            // Fingers: proximal (1 stretched on Z, spread on Y), intermediate (2 stretched), distal (3 stretched).
            foreach (var (hand, arm) in new[] { (_human.m_LeftHand, 0), (_human.m_RightHand, 1) })
            {
                if (hand?.m_HandBoneIndex == null)
                    continue;
                for (var finger = 0; finger < 5; finger++)
                    for (var phalanx = 0; phalanx < 3; phalanx++)
                    {
                        var index = finger * 3 + phalanx;
                        if (index >= hand.m_HandBoneIndex.Length || hand.m_HandBoneIndex[index] is var node && (node < 0 || node >= nodes))
                            continue;
                        var baseAttribute = FingerCode + (arm * 5 + finger) * 4;
                        _nodeMuscles[node][2] = baseAttribute + (phalanx == 0 ? 0 : phalanx + 1);
                        if (phalanx == 0)
                            _nodeMuscles[node][1] = baseAttribute + 1;
                    }
            }
            _hipsNode = _human.m_HumanBoneIndex.Length > 0 ? _human.m_HumanBoneIndex[0] : -1;
        }

        public bool HasHumanCurves(ImportedKeyframedAnimation animation) => animation.HumanCurves.Keys.Any(k => k >= Muscles && k < Fingers + 40);

        /// <summary>
        /// The curve attribute of a muscle (stock <c>MuscleType</c> order). Stock Unity lays out 55 body muscles then 40
        /// finger muscles (137 curves with root and limbs); Endfield's engine adds three entries after each leg's eight
        /// (143 curves), which shifts the right leg by 3 and the arms and fingers by 6.
        /// </summary>
        internal static int MuscleAttribute(int muscle, bool legExtras)
        {
            if (!legExtras || muscle < 21)
                return Muscles + muscle;
            if (muscle < 37)
            {
                var leg = (muscle - 21) / 8;
                var dof = (muscle - 21) % 8;
                return Muscles + 21 + leg * 11 + dof + (dof >= LegExtraAt ? 3 : 0);
            }
            return Muscles + muscle + ArmShift;
        }

        /// <summary>How far the arm muscles sit after their stock attribute, and where the three leg extras start in each leg (checked against hand IK goals).</summary>
        private const int ArmShift = 6;
        private const int LegExtraAt = 8;

        internal static int FingerAttribute(int finger, bool legExtras) => Fingers + finger + (legExtras ? 6 : 0);

        /// <summary>The global positions of the last <see cref="Pose"/>, per human skeleton node, with its body rotation and position.</summary>
        internal TkVector3[] LastPositions { get; private set; } = Array.Empty<TkVector3>();
        internal (TkQuaternion Rotation, TkVector3 Position) LastBody { get; private set; }

        private static bool HasLegExtras(ImportedKeyframedAnimation animation) => animation.HumanCurves.Keys.Count(k => k < Fingers + 46) >= 143;

        /// <summary>The transform paths (relative to the Animator) of the bones this humanoid drives.</summary>
        public IEnumerable<string> BonePaths => _paths.Where(p => !string.IsNullOrEmpty(p)).Select(p => p!);

        /// <summary>
        /// Global rotations (and the hips' position) of the human bones at a time, in Unity space relative to the Animator,
        /// keyed by transform path.
        /// </summary>
        public Dictionary<string, (TkQuaternion Rotation, TkVector3? Position)> Pose(ImportedKeyframedAnimation animation, float time)
        {
            var legExtras = HasLegExtras(animation);
            int AttributeOf(int code) => code < 0 ? -1 : code >= FingerCode ? FingerAttribute(code - FingerCode, legExtras) : MuscleAttribute(code, legExtras);
            float Curve(int attribute) =>
                attribute >= 0 && animation.HumanCurves.TryGetValue((uint)attribute, out var keys) && keys.Count > 0
                    ? ViewerAnimator.Sample(keys, time, v => v, (a, b, t) => a + (b - a) * t) : 0f;

            var nodes = _human.m_Skeleton.m_Node;
            var globalRotation = new TkQuaternion[nodes.Count];
            var globalPosition = new TkVector3[nodes.Count];
            var result = new Dictionary<string, (TkQuaternion, TkVector3?)>(StringComparer.Ordinal);
            var rest = _human.m_SkeletonPose.m_X;

            // The body (root) pose: RootT is normalised by the human scale; the hips sit at the root's offset (m_RootX).
            var rootPosition = new TkVector3(Curve(Root), Curve(Root + 1), Curve(Root + 2)) * _human.m_Scale;
            var rootRotation = new TkQuaternion(Curve(Root + 3), Curve(Root + 4), Curve(Root + 5), Curve(Root + 6));
            if (rootRotation.LengthSquared < 1e-8f)
                rootRotation = TkQuaternion.Identity;
            rootRotation.Normalize();
            // m_RootX is the body's rest transform in avatar space; the hips keep their rest offset from the body.
            var rootX = _human.m_RootX;
            var bodyDelta = rootRotation * TkQuaternion.Invert(Q(rootX.q));
            var hipsRestRotation = TkQuaternion.Identity;
            var hipsRestPosition = TkVector3.Zero;
            for (var n = _hipsNode; n >= 0 && n < rest.Length; n = nodes[n].m_ParentId)
            {
                hipsRestPosition = V(rest[n].t) + TkVector3.Transform(hipsRestPosition, Q(rest[n].q));
                hipsRestRotation = Q(rest[n].q) * hipsRestRotation;
            }
            var hipsRotation = bodyDelta * hipsRestRotation;
            var hipsPosition = rootPosition + TkVector3.Transform(hipsRestPosition - V(rootX.t), bodyDelta);

            for (var n = 0; n < nodes.Count; n++)
            {
                var parent = nodes[n].m_ParentId;
                var local = n < rest.Length ? Q(rest[n].q) : TkQuaternion.Identity;
                var axesIndex = nodes[n].m_AxesId;
                if (axesIndex >= 0 && axesIndex < _human.m_Skeleton.m_AxesArray.Count && _nodeMuscles[n].Any(m => m >= 0))
                {
                    var muscles = new TkVector3(Curve(AttributeOf(_nodeMuscles[n][0])), Curve(AttributeOf(_nodeMuscles[n][1])), Curve(AttributeOf(_nodeMuscles[n][2])));
                    local = AxesToQuaternion(_human.m_Skeleton.m_AxesArray[axesIndex], muscles);
                }
                if (n == _hipsNode)
                {
                    globalRotation[n] = hipsRotation;
                    globalPosition[n] = hipsPosition;
                }
                else if (parent >= 0 && parent < n)
                {
                    globalRotation[n] = globalRotation[parent] * local;
                    globalPosition[n] = globalPosition[parent] + TkVector3.Transform(n < rest.Length ? V(rest[n].t) : TkVector3.Zero, globalRotation[parent]);
                }
                else
                {
                    globalRotation[n] = local;
                    globalPosition[n] = n < rest.Length ? V(rest[n].t) : TkVector3.Zero;
                }
                if (_paths[n] is { } path && (_nodeMuscles[n].Any(m => m >= 0) || n == _hipsNode))
                    result[path] = (globalRotation[n], n == _hipsNode ? globalPosition[n] : null);
            }
            LastPositions = globalPosition;
            LastBody = (rootRotation, rootPosition);
            return result;
        }

        /// <summary>Mecanim's axes: muscle values (-1..1) to angles through the limits and signs, then pre × roll/swing × post⁻¹.</summary>
        internal static TkQuaternion AxesToQuaternion(Axes axes, TkVector3 muscles)
        {
            var min = axes.m_Limit.m_Min is Vector3 a ? new TkVector3(a.X, a.Y, a.Z) : axes.m_Limit.m_Min is Vector4 a4 ? new TkVector3(a4.X, a4.Y, a4.Z) : TkVector3.Zero;
            var max = axes.m_Limit.m_Max is Vector3 b ? new TkVector3(b.X, b.Y, b.Z) : axes.m_Limit.m_Max is Vector4 b4 ? new TkVector3(b4.X, b4.Y, b4.Z) : TkVector3.Zero;
            var sign = axes.m_Sgn is Vector3 s ? new TkVector3(s.X, s.Y, s.Z) : axes.m_Sgn is Vector4 s4 ? new TkVector3(s4.X, s4.Y, s4.Z) : TkVector3.One;
            float Unproject(float m, float lo, float hi) => m < 0 ? -m * lo : m * hi;
            var angles = new TkVector3(Unproject(muscles.X, min.X, max.X), Unproject(muscles.Y, min.Y, max.Y), Unproject(muscles.Z, min.Z, max.Z)) * sign;
            static float HalfTan(float angle) => MathF.Tan(Math.Clamp(angle * 0.5f, -MathF.PI / 2 + 1e-4f, MathF.PI / 2 - 1e-4f));
            var h = new TkVector3(HalfTan(angles.X), HalfTan(angles.Y), HalfTan(angles.Z));
            // ZYRoll: roll about X, then swing in Y and Z.
            var swing = new TkQuaternion(h.X, h.Y + h.X * h.Z, h.Z - h.X * h.Y, 1);
            swing.Normalize();
            var pre = new TkQuaternion(axes.m_PreQ.X, axes.m_PreQ.Y, axes.m_PreQ.Z, axes.m_PreQ.W);
            var post = new TkQuaternion(axes.m_PostQ.X, axes.m_PostQ.Y, axes.m_PostQ.Z, axes.m_PostQ.W);
            var result = pre * swing * TkQuaternion.Invert(post);
            result.Normalize();
            return result;
        }

        /// <summary>The inverse of <see cref="AxesToQuaternion"/>: the muscle values that give a local rotation.</summary>
        internal static TkVector3 QuaternionToAxes(Axes axes, TkQuaternion local)
        {
            var pre = new TkQuaternion(axes.m_PreQ.X, axes.m_PreQ.Y, axes.m_PreQ.Z, axes.m_PreQ.W);
            var post = new TkQuaternion(axes.m_PostQ.X, axes.m_PostQ.Y, axes.m_PostQ.Z, axes.m_PostQ.W);
            var swing = TkQuaternion.Invert(pre) * local * post;
            if (swing.W < 0)
                swing = new TkQuaternion(-swing.X, -swing.Y, -swing.Z, -swing.W);
            var x = swing.X / swing.W;
            var y = swing.Y / swing.W;
            var z = swing.Z / swing.W;
            // y = hy + hx·hz, z = hz − hx·hy.
            var hy = (y - x * z) / (1 + x * x);
            var hz = (z + x * y) / (1 + x * x);
            var angles = new TkVector3(2 * MathF.Atan(x), 2 * MathF.Atan(hy), 2 * MathF.Atan(hz));
            var min = axes.m_Limit.m_Min is Vector3 a ? new TkVector3(a.X, a.Y, a.Z) : axes.m_Limit.m_Min is Vector4 a4 ? new TkVector3(a4.X, a4.Y, a4.Z) : TkVector3.Zero;
            var max = axes.m_Limit.m_Max is Vector3 b ? new TkVector3(b.X, b.Y, b.Z) : axes.m_Limit.m_Max is Vector4 b4 ? new TkVector3(b4.X, b4.Y, b4.Z) : TkVector3.Zero;
            var sign = axes.m_Sgn is Vector3 s ? new TkVector3(s.X, s.Y, s.Z) : axes.m_Sgn is Vector4 s4 ? new TkVector3(s4.X, s4.Y, s4.Z) : TkVector3.One;
            static float Project(float angle, float lo, float hi) => angle < 0 ? (lo != 0 ? -angle / lo : 0) : (hi != 0 ? angle / hi : 0);
            angles = new TkVector3(angles.X * sign.X, angles.Y * sign.Y, angles.Z * sign.Z);
            return new TkVector3(Project(angles.X, min.X, max.X), Project(angles.Y, min.Y, max.Y), Project(angles.Z, min.Z, max.Z));
        }

        private static TkQuaternion Q(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
        private static TkVector3 V(Vector3 v) => new(v.X, v.Y, v.Z);
    }
}
