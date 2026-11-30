using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SevenZip;

namespace AnimeStudio
{
    /// <summary>
    /// Reverse lookup from a Unity animation binding attribute (CRC32 of the property path)
    /// to the property path. The first path producing a given CRC wins.
    /// </summary>
    public sealed class CrcReverseLookup
    {
        private static readonly ConcurrentDictionary<string, CrcReverseLookup> s_namedCache = new ConcurrentDictionary<string, CrcReverseLookup>(StringComparer.Ordinal);
        private static readonly ConditionalWeakTable<TypeTree, CrcReverseLookup> s_typeTreeCache = new ConditionalWeakTable<TypeTree, CrcReverseLookup>();

        private readonly Dictionary<uint, string> m_paths = new Dictionary<uint, string>();

        public static readonly CrcReverseLookup Empty = new CrcReverseLookup(Array.Empty<string>());

        public CrcReverseLookup(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }
                var crc = CRC.CalculateDigestUTF8(path);
                if (!m_paths.ContainsKey(crc))
                {
                    m_paths.Add(crc, path);
                }
            }
        }

        public int Count => m_paths.Count;

        public bool TryResolve(uint crc, out string path) => m_paths.TryGetValue(crc, out path);

        /// <summary>Returns a process-wide cached lookup for a static path set identified by <paramref name="key"/>.</summary>
        public static CrcReverseLookup GetOrCreate(string key, Func<IEnumerable<string>> pathFactory)
        {
            return s_namedCache.GetOrAdd(key, _ => new CrcReverseLookup(pathFactory()));
        }

        /// <summary>Returns a lookup over every animatable path of <paramref name="typeTree"/>, cached per type tree instance.</summary>
        public static CrcReverseLookup ForTypeTree(TypeTree typeTree)
        {
            if (typeTree?.m_Nodes == null || typeTree.m_Nodes.Count == 0)
            {
                return Empty;
            }
            return s_typeTreeCache.GetValue(typeTree, tree => new CrcReverseLookup(TypeTreePropertyPaths.Enumerate(tree.m_Nodes)));
        }
    }

    /// <summary>
    /// Enumerates property paths of a type tree in Unity's animation binding format
    /// (fields joined by '.', array elements as <c>field.Array.data[N]</c>).
    /// </summary>
    public static class TypeTreePropertyPaths
    {
        public const int DefaultMaxArrayElements = 32;
        public const int NestedMaxArrayElements = 4;
        public const int MaxPaths = 1 << 18;

        public static IEnumerable<string> Enumerate(List<TypeTreeNode> nodes, int maxArrayElements = DefaultMaxArrayElements)
        {
            var result = new List<string>();
            if (nodes == null || nodes.Count == 0)
            {
                return result;
            }
            var children = BuildChildren(nodes);
            foreach (var child in children[0])
            {
                Visit(nodes, children, child, nodes[child].m_Name, 0, maxArrayElements, result);
            }
            return result;
        }

        private static List<int>[] BuildChildren(List<TypeTreeNode> nodes)
        {
            var children = new List<int>[nodes.Count];
            var stack = new Stack<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                children[i] = new List<int>();
                while (stack.Count > 0 && nodes[stack.Peek()].m_Level >= nodes[i].m_Level)
                {
                    stack.Pop();
                }
                if (stack.Count > 0)
                {
                    children[stack.Peek()].Add(i);
                }
                stack.Push(i);
            }
            return children;
        }

        private static bool IsArrayNode(TypeTreeNode node) => node.m_Type == "Array" || (node.m_TypeFlags & 1) != 0;

        private static void Visit(List<TypeTreeNode> nodes, List<int>[] children, int index, string path, int arrayDepth, int maxArrayElements, List<string> result)
        {
            if (result.Count >= MaxPaths)
            {
                return;
            }
            var node = nodes[index];
            var nodeChildren = children[index];
            // strings and curves are not animatable float/int properties
            if (node.m_Type == "string" || node.m_Type == "AnimationCurve")
            {
                return;
            }
            // object references are bound as a whole (PPtr curves)
            if (node.m_Type != null && node.m_Type.StartsWith("PPtr<", StringComparison.Ordinal))
            {
                result.Add(path);
                return;
            }
            if (nodeChildren.Count == 0)
            {
                result.Add(path);
                return;
            }
            foreach (var childIndex in nodeChildren)
            {
                var child = nodes[childIndex];
                if (IsArrayNode(child))
                {
                    VisitArray(nodes, children, childIndex, path + "." + child.m_Name, arrayDepth, maxArrayElements, result);
                }
                else
                {
                    Visit(nodes, children, childIndex, path + "." + child.m_Name, arrayDepth, maxArrayElements, result);
                }
            }
        }

        private static void VisitArray(List<TypeTreeNode> nodes, List<int>[] children, int arrayIndex, string arrayPath, int arrayDepth, int maxArrayElements, List<string> result)
        {
            int dataIndex = -1;
            foreach (var childIndex in children[arrayIndex])
            {
                if (nodes[childIndex].m_Name == "data")
                {
                    dataIndex = childIndex;
                }
            }
            if (dataIndex < 0)
            {
                return;
            }
            int count = arrayDepth == 0 ? maxArrayElements : Math.Min(maxArrayElements, NestedMaxArrayElements);
            for (int i = 0; i < count; i++)
            {
                Visit(nodes, children, dataIndex, $"{arrayPath}.data[{i}]", arrayDepth + 1, maxArrayElements, result);
            }
        }
    }

    /// <summary>
    /// Static property path sets for engine components whose animated attributes are CRC hashed,
    /// used when the asset files carry no type tree for the class.
    /// </summary>
    public static class KnownCurvePropertyPaths
    {
        public const int MaxSourceIndex = 32;

        private static readonly string[] s_rgba = { "r", "g", "b", "a" };
        private static readonly string[] s_xyz = { "x", "y", "z" };

        public static IReadOnlyList<string> ParticleSystem => s_particleSystem.Value;
        public static IReadOnlyList<string> LineRenderer => s_lineRenderer.Value;
        public static IReadOnlyList<string> TrailRenderer => s_trailRenderer.Value;

        private static readonly Lazy<List<string>> s_particleSystem = new Lazy<List<string>>(BuildParticleSystem);
        private static readonly Lazy<List<string>> s_lineRenderer = new Lazy<List<string>>(() => BuildRenderer(true));
        private static readonly Lazy<List<string>> s_trailRenderer = new Lazy<List<string>>(() => BuildRenderer(false));

        public static IReadOnlyList<string> Constraint(BindingCustomType type)
        {
            switch (type)
            {
                case BindingCustomType.PositionConstraint:
                case BindingCustomType.RotationConstraint:
                case BindingCustomType.ScaleConstraint:
                case BindingCustomType.AimConstraint:
                case BindingCustomType.ParentConstraint:
                case BindingCustomType.LookAtConstraint:
                    return s_constraints.GetOrAdd(type, BuildConstraint);
                default:
                    return Array.Empty<string>();
            }
        }

        private static readonly ConcurrentDictionary<BindingCustomType, List<string>> s_constraints = new ConcurrentDictionary<BindingCustomType, List<string>>();

        // field kinds: f = leaf, C = MinMaxCurve, G = MinMaxGradient, V2/V3/V4 = vector, RGBA = color, M = MultiModeParameter
        private static void Add(List<string> paths, string path, string kind)
        {
            switch (kind)
            {
                case "f":
                    paths.Add(path);
                    break;
                case "C":
                    paths.Add(path + ".minMaxState");
                    paths.Add(path + ".scalar");
                    paths.Add(path + ".minScalar");
                    break;
                case "G":
                    paths.Add(path + ".minMaxState");
                    foreach (var c in s_rgba)
                    {
                        paths.Add(path + ".minColor." + c);
                    }
                    foreach (var c in s_rgba)
                    {
                        paths.Add(path + ".maxColor." + c);
                    }
                    break;
                case "V2":
                    paths.Add(path + ".x");
                    paths.Add(path + ".y");
                    break;
                case "V3":
                    foreach (var c in s_xyz)
                    {
                        paths.Add(path + "." + c);
                    }
                    break;
                case "V4":
                    foreach (var c in s_xyz)
                    {
                        paths.Add(path + "." + c);
                    }
                    paths.Add(path + ".w");
                    break;
                case "RGBA":
                    foreach (var c in s_rgba)
                    {
                        paths.Add(path + "." + c);
                    }
                    break;
                case "M":
                    paths.Add(path + ".value");
                    paths.Add(path + ".mode");
                    paths.Add(path + ".spread");
                    Add(paths, path + ".speed", "C");
                    break;
                default:
                    throw new ArgumentException($"Unknown field kind {kind}", nameof(kind));
            }
        }

        private static void AddFields(List<string> paths, string prefix, string spec)
        {
            foreach (var entry in spec.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = entry.IndexOf(':');
                var name = separator < 0 ? entry : entry.Substring(0, separator);
                var kind = separator < 0 ? "f" : entry.Substring(separator + 1);
                Add(paths, prefix.Length == 0 ? name : prefix + "." + name, kind);
            }
        }

        // Field layout of the ParticleSystem component and its modules as serialized by Unity 5.x-2023.
        private static readonly (string Module, string Fields)[] s_particleSystemLayout =
        {
            ("", "lengthInSec simulationSpeed stopAction cullingMode ringBufferMode ringBufferLoopRange:V2 emitterVelocityMode looping prewarm playOnAwake useUnscaledTime autoRandomSeed useRigidbodyForVelocity startDelay:C moveWithTransform moveWithCustomTransform scalingMode randomSeed speed"),
            ("InitialModule", "enabled startLifetime:C startSpeed:C startColor:G startSize:C startSizeY:C startSizeZ:C startRotationX:C startRotationY:C startRotation:C randomizeRotationDirection gravitySource maxNumParticles customEmitterVelocity:V3 size3D rotation3D gravityModifier:C gravityModifier"),
            ("ShapeModule", "enabled type angle length boxThickness:V3 radiusThickness donutRadius m_Position:V3 m_Rotation:V3 m_Scale:V3 placementMode m_MeshMaterialIndex m_MeshNormalOffset m_MeshSpawn:M m_Mesh m_MeshRenderer m_SkinnedMeshRenderer m_Sprite m_SpriteRenderer m_UseMeshMaterialIndex m_UseMeshColors alignToDirection m_Texture m_TextureClipChannel m_TextureClipThreshold m_TextureUVChannel m_TextureColorAffectsParticles m_TextureAlphaAffectsParticles m_TextureBilinearFiltering randomDirectionAmount sphericalDirectionAmount randomPositionAmount radius:M arc:M radius boxX boxY boxZ arc"),
            ("EmissionModule", "enabled rateOverTime:C rateOverDistance:C m_BurstCount rate:C cnt0 cnt1 cnt2 cnt3 cntmax0 cntmax1 cntmax2 cntmax3 time0 time1 time2 time3"),
            ("SizeModule", "enabled curve:C y:C z:C separateAxes"),
            ("RotationModule", "enabled x:C y:C curve:C separateAxes"),
            ("ColorModule", "enabled gradient:G"),
            ("UVModule", "enabled mode timeMode fps frameOverTime:C startFrame:C speedRange:V2 tilesX tilesY animationType rowIndex cycles uvChannelMask rowMode flipU flipV randomRow"),
            ("VelocityModule", "enabled x:C y:C z:C orbitalX:C orbitalY:C orbitalZ:C orbitalOffsetX:C orbitalOffsetY:C orbitalOffsetZ:C radial:C speedModifier:C inWorldSpace"),
            ("InheritVelocityModule", "enabled m_Mode m_Curve:C"),
            ("LifetimeByEmitterSpeedModule", "enabled m_Curve:C m_Range:V2"),
            ("ForceModule", "enabled x:C y:C z:C inWorldSpace randomizePerFrame"),
            ("ExternalForcesModule", "enabled multiplierCurve:C multiplier influenceFilter influenceMask"),
            ("ClampVelocityModule", "enabled x:C y:C z:C magnitude:C separateAxis inWorldSpace multiplyDragByParticleSize multiplyDragByParticleVelocity dampen drag:C"),
            ("NoiseModule", "enabled strength:C strengthY:C strengthZ:C separateAxes frequency damping octaves octaveMultiplier octaveScale quality scrollSpeed:C remap:C remapY:C remapZ:C remapEnabled positionAmount:C rotationAmount:C sizeAmount:C"),
            ("SizeBySpeedModule", "enabled curve:C y:C z:C range:V2 separateAxes"),
            ("RotationBySpeedModule", "enabled x:C y:C curve:C separateAxes range:V2"),
            ("ColorBySpeedModule", "enabled gradient:G range:V2"),
            ("CollisionModule", "enabled type collisionMode colliderForce multiplyColliderForceByParticleSize multiplyColliderForceByParticleSpeed multiplyColliderForceByCollisionAngle m_Dampen:C m_Bounce:C m_EnergyLossOnCollision:C minKillSpeed maxKillSpeed radiusScale collidesWith maxCollisionShapes quality voxelSize collisionMessages collidesWithDynamic interiorCollisions"),
            ("TriggerModule", "enabled inside outside enter exit colliderQueryMode radiusScale"),
            ("SubModule", "enabled"),
            ("LightsModule", "enabled ratio light randomDistribution color range intensity rangeCurve:C intensityCurve:C maxLights"),
            ("TrailModule", "enabled mode ratio lifetime:C minVertexDistance textureMode textureScale:V2 ribbonCount shadowBias worldSpace dieWithParticles sizeAffectsWidth sizeAffectsLifetime inheritParticleColor generateLightingData splitSubEmitterRibbons attachRibbonsToTransform colorOverLifetime:G widthOverTrail:C colorOverTrail:G"),
            ("CustomDataModule", "enabled mode0 vectorComponentCount0 color0:G vector0_0:C vector0_1:C vector0_2:C vector0_3:C mode1 vectorComponentCount1 color1:G vector1_0:C vector1_1:C vector1_2:C vector1_3:C"),
        };

        private static List<string> BuildParticleSystem()
        {
            var paths = new List<string>();
            foreach (var (module, fields) in s_particleSystemLayout)
            {
                AddFields(paths, module, fields);
            }
            for (int i = 0; i < 8; i++)
            {
                var burst = $"EmissionModule.m_Bursts.Array.data[{i}]";
                AddFields(paths, burst, "time countCurve:C cycleCount repeatInterval probability minCount maxCount");
            }
            for (int i = 0; i < 8; i++)
            {
                paths.Add($"CollisionModule.m_Planes.Array.data[{i}]");
                paths.Add($"SubModule.subEmitters.Array.data[{i}].emitter");
                paths.Add($"SubModule.subEmitters.Array.data[{i}].type");
                paths.Add($"SubModule.subEmitters.Array.data[{i}].properties");
                paths.Add($"SubModule.subEmitters.Array.data[{i}].emitProbability");
                paths.Add($"UVModule.sprites.Array.data[{i}].sprite");
                paths.Add($"ExternalForcesModule.influenceList.Array.data[{i}]");
            }
            return paths;
        }

        private static void AddRendererBase(List<string> paths)
        {
            AddFields(paths, "", "m_Enabled m_CastShadows m_ReceiveShadows m_DynamicOccludee m_StaticShadowCaster m_MotionVectors m_LightProbeUsage m_ReflectionProbeUsage m_RayTracingMode m_RayTraceProcedural m_RenderingLayerMask m_RendererPriority m_LightmapIndex m_LightmapIndexDynamic m_LightmapTilingOffset:V4 m_LightmapTilingOffsetDynamic:V4 m_SortingLayerID m_SortingLayer m_SortingOrder m_ProbeAnchor m_LightProbeVolumeOverride m_SelectedEditorRenderState m_MinimumChartSize m_AutoUVMaxDistance m_AutoUVMaxAngle m_LightmapParameters m_ScaleInLightmap m_ReceiveGI m_PreserveUVs m_IgnoreNormalsForChartDetection m_ImportantGI m_StitchLightmapSeams m_SmallMeshCulling");
            for (int i = 0; i < KnownCurvePropertyPaths.MaxSourceIndex; i++)
            {
                paths.Add($"m_Materials.Array.data[{i}]");
            }
        }

        private static void AddLineParameters(List<string> paths)
        {
            AddFields(paths, "m_Parameters", "widthMultiplier numCornerVertices numCapVertices alignment textureMode textureScale:V2 shadowBias generateLightingData");
            for (int i = 0; i < 8; i++)
            {
                Add(paths, $"m_Parameters.colorGradient.key{i}", "RGBA");
            }
            for (int i = 0; i < 8; i++)
            {
                paths.Add($"m_Parameters.colorGradient.ctime{i}");
            }
            for (int i = 0; i < 8; i++)
            {
                paths.Add($"m_Parameters.colorGradient.atime{i}");
            }
            AddFields(paths, "m_Parameters.colorGradient", "m_Mode m_ColorSpace m_NumColorKeys m_NumAlphaKeys");
            // Unity < 5.5 line parameters
            AddFields(paths, "m_Parameters", "startWidth endWidth m_StartColor:RGBA m_EndColor:RGBA");
        }

        private static List<string> BuildRenderer(bool lineRenderer)
        {
            var paths = new List<string>();
            AddLineParameters(paths);
            if (lineRenderer)
            {
                AddFields(paths, "", "m_UseWorldSpace m_Loop m_ApplyActiveColorSpace m_MaskInteraction");
                for (int i = 0; i < KnownCurvePropertyPaths.MaxSourceIndex; i++)
                {
                    Add(paths, $"m_Positions.Array.data[{i}]", "V3");
                }
            }
            else
            {
                AddFields(paths, "", "m_Time m_PreviewTimeScale m_MinVertexDistance m_MaskInteraction m_Autodestruct m_Emitting m_ApplyActiveColorSpace m_StartWidth m_EndWidth");
                for (int i = 0; i < 5; i++)
                {
                    Add(paths, $"m_Colors.m_Color[{i}]", "RGBA");
                }
            }
            AddRendererBase(paths);
            return paths;
        }

        private static List<string> BuildConstraint(BindingCustomType type)
        {
            var paths = new List<string>();
            AddFields(paths, "", "m_Enabled m_Weight m_IsContraintActive m_IsLocked");
            switch (type)
            {
                case BindingCustomType.PositionConstraint:
                    AddFields(paths, "", "m_TranslationAtRest:V3 m_TranslationOffset:V3 m_AffectTranslationX m_AffectTranslationY m_AffectTranslationZ");
                    break;
                case BindingCustomType.RotationConstraint:
                    AddFields(paths, "", "m_RotationAtRest:V3 m_RotationOffset:V3 m_AffectRotationX m_AffectRotationY m_AffectRotationZ");
                    break;
                case BindingCustomType.ScaleConstraint:
                    AddFields(paths, "", "m_ScaleAtRest:V3 m_ScaleOffset:V3 m_AffectScalingX m_AffectScalingY m_AffectScalingZ");
                    break;
                case BindingCustomType.AimConstraint:
                    AddFields(paths, "", "m_RotationAtRest:V3 m_RotationOffset:V3 m_AffectRotationX m_AffectRotationY m_AffectRotationZ m_AimVector:V3 m_UpVector:V3 m_WorldUpVector:V3 m_WorldUpObject m_UpType");
                    break;
                case BindingCustomType.ParentConstraint:
                    AddFields(paths, "", "m_TranslationAtRest:V3 m_RotationAtRest:V3 m_AffectTranslationX m_AffectTranslationY m_AffectTranslationZ m_AffectRotationX m_AffectRotationY m_AffectRotationZ");
                    for (int i = 0; i < MaxSourceIndex; i++)
                    {
                        Add(paths, $"m_TranslationOffsets.Array.data[{i}]", "V3");
                        Add(paths, $"m_RotationOffsets.Array.data[{i}]", "V3");
                    }
                    break;
                case BindingCustomType.LookAtConstraint:
                    AddFields(paths, "", "m_RotationAtRest:V3 m_RotationOffset:V3 m_Roll m_WorldUpObject m_UseUpObject");
                    break;
            }
            for (int i = 0; i < MaxSourceIndex; i++)
            {
                paths.Add($"m_Sources.Array.data[{i}].sourceTransform");
                paths.Add($"m_Sources.Array.data[{i}].weight");
            }
            return paths;
        }
    }

    /// <summary>
    /// Supplies type trees for engine classes and scripts referenced by animation bindings.
    /// </summary>
    public class AnimationTypeTreeSource
    {
        private readonly Func<int, TypeTree> m_classProvider;
        private readonly Func<MonoScript, TypeTree> m_scriptProvider;

        public AnimationTypeTreeSource(Func<int, TypeTree> classProvider, Func<MonoScript, TypeTree> scriptProvider)
        {
            m_classProvider = classProvider;
            m_scriptProvider = scriptProvider;
        }

        /// <summary>Type trees from the loaded serialized files, falling back to the dummy-DLL assembly loader for scripts.</summary>
        public static AnimationTypeTreeSource FromAssets(SerializedFile origin, AssemblyLoader assemblyLoader)
        {
            return new AnimationTypeTreeSource(
                classID => FindClassTypeTree(origin, classID),
                script => FindScriptTypeTree(origin, script) ?? MonoBehaviourConverter.ConvertScriptToTypeTree(script, assemblyLoader));
        }

        public TypeTree FindClassTypeTree(int classID) => m_classProvider?.Invoke(classID);

        public TypeTree FindScriptTypeTree(MonoScript script) => script == null ? null : m_scriptProvider?.Invoke(script);

        private static IEnumerable<SerializedFile> EnumerateFiles(SerializedFile origin)
        {
            if (origin == null)
            {
                yield break;
            }
            yield return origin;
            var files = origin.assetsManager?.assetsFileList;
            if (files == null)
            {
                yield break;
            }
            foreach (var file in files)
            {
                if (file != origin)
                {
                    yield return file;
                }
            }
        }

        private static bool HasNodes(SerializedType type) => type?.m_Type?.m_Nodes != null && type.m_Type.m_Nodes.Count > 0;

        public static TypeTree FindClassTypeTree(SerializedFile origin, int classID)
        {
            foreach (var file in EnumerateFiles(origin))
            {
                if (file.m_Types == null)
                {
                    continue;
                }
                foreach (var type in file.m_Types)
                {
                    if (type.classID == classID && HasNodes(type))
                    {
                        return type.m_Type;
                    }
                }
            }
            return null;
        }

        public static TypeTree FindScriptTypeTree(SerializedFile origin, MonoScript script)
        {
            foreach (var file in EnumerateFiles(origin))
            {
                if (file.m_Types == null)
                {
                    continue;
                }
                foreach (var type in file.m_Types)
                {
                    if (type.classID != (int)ClassIDType.MonoBehaviour || !HasNodes(type))
                    {
                        continue;
                    }
                    if (IsSameScript(type, file, script))
                    {
                        return type.m_Type;
                    }
                }
            }
            return null;
        }

        private static bool IsSameScript(SerializedType type, SerializedFile file, MonoScript script)
        {
            if (!string.IsNullOrEmpty(type.m_KlassName))
            {
                return type.m_KlassName == script.m_ClassName
                    && (type.m_NameSpace ?? "") == (script.m_Namespace ?? "")
                    && SameAssembly(type.m_AsmName, script.m_AssemblyName);
            }
            if (!file.TryGetScriptType(type.m_ScriptTypeIndex, out var identifier))
            {
                return false;
            }
            var pointer = new PPtr<MonoScript>(identifier.localSerializedFileIndex, identifier.localIdentifierInFile, file);
            if (!pointer.TryGet(out var candidate))
            {
                return false;
            }
            return ReferenceEquals(candidate, script)
                || (candidate.m_ClassName == script.m_ClassName
                    && (candidate.m_Namespace ?? "") == (script.m_Namespace ?? "")
                    && SameAssembly(candidate.m_AssemblyName, script.m_AssemblyName));
        }

        private static bool SameAssembly(string left, string right)
        {
            static string Normalize(string name)
            {
                name ??= "";
                return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
            }
            return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Resolves CRC32-hashed animation binding attributes back to property paths, with per-instance memoization.
    /// </summary>
    public sealed class CurvePropertyResolver
    {
        private readonly AnimationTypeTreeSource m_source;
        private readonly Dictionary<int, CrcReverseLookup> m_classLookups = new Dictionary<int, CrcReverseLookup>();
        private readonly Dictionary<MonoScript, CrcReverseLookup> m_scriptLookups = new Dictionary<MonoScript, CrcReverseLookup>();
        private readonly Dictionary<(int, uint), string> m_classMemo = new Dictionary<(int, uint), string>();
        private readonly Dictionary<(MonoScript, uint), string> m_scriptMemo = new Dictionary<(MonoScript, uint), string>();

        public CurvePropertyResolver(AnimationTypeTreeSource source)
        {
            m_source = source;
        }

        /// <summary>Resolves a script (MonoBehaviour) field path; null when no serialized field path matches.</summary>
        public string ResolveScriptProperty(MonoScript script, uint attribute)
        {
            if (script == null)
            {
                return null;
            }
            if (m_scriptMemo.TryGetValue((script, attribute), out var memo))
            {
                return memo;
            }
            if (!m_scriptLookups.TryGetValue(script, out var lookup))
            {
                lookup = CrcReverseLookup.ForTypeTree(m_source?.FindScriptTypeTree(script));
                m_scriptLookups.Add(script, lookup);
            }
            lookup.TryResolve(attribute, out var path);
            m_scriptMemo[(script, attribute)] = path;
            return path;
        }

        /// <summary>
        /// Resolves an engine class property path from the class type tree, then from <paramref name="knownPaths"/>;
        /// null when neither matches.
        /// </summary>
        public string ResolveClassProperty(int classID, uint attribute, IReadOnlyList<string> knownPaths = null, string knownPathsKey = null)
        {
            if (m_classMemo.TryGetValue((classID, attribute), out var memo))
            {
                return memo;
            }
            if (!m_classLookups.TryGetValue(classID, out var lookup))
            {
                lookup = CrcReverseLookup.ForTypeTree(m_source?.FindClassTypeTree(classID));
                m_classLookups.Add(classID, lookup);
            }
            if (!lookup.TryResolve(attribute, out var path) && knownPaths != null && knownPaths.Count > 0)
            {
                var known = CrcReverseLookup.GetOrCreate(knownPathsKey ?? $"class:{classID}", () => knownPaths);
                known.TryResolve(attribute, out path);
            }
            m_classMemo[(classID, attribute)] = path;
            return path;
        }
    }
}
