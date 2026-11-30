using System;
using System.Collections.Generic;
using SevenZip;
using System.Linq;

namespace AnimeStudio
{
    public sealed class CustomCurveResolver
    {
        public CustomCurveResolver(AnimationClip clip)
            : this(clip, new CurvePropertyResolver(AnimationTypeTreeSource.FromAssets(clip?.assetsFile, null)))
        {
        }

        public CustomCurveResolver(AnimationClip clip, CurvePropertyResolver propertyResolver)
        {
            if (clip == null)
            {
                throw new ArgumentNullException(nameof(clip));
            }
            m_clip = clip;
            m_propertyResolver = propertyResolver ?? throw new ArgumentNullException(nameof(propertyResolver));
        }

        /// <summary>
        /// Resolver without a clip: custom types that need the scene hierarchy (blend shapes, material
        /// properties) fall back to their numeric names; everything else resolves normally.
        /// </summary>
        public CustomCurveResolver(CurvePropertyResolver propertyResolver)
        {
            m_propertyResolver = propertyResolver ?? throw new ArgumentNullException(nameof(propertyResolver));
        }

        public string ToAttributeName(BindingCustomType type, uint attribute, string path)
        {
            switch (type)
            {
                case BindingCustomType.BlendShape:
                    {
                        const string Prefix = "blendShape.";
                        if (AnimationClipConverter.UnknownPathRegex.IsMatch(path))
                        {
                            return Prefix + attribute;
                        }

                        foreach (GameObject root in Roots)
                        {
                            var rootTransform = root.m_Transform;
                            var child = rootTransform.FindChild(path);
                            if (child == null)
                            {
                                continue;
                            }
                            SkinnedMeshRenderer skin = null;
                            if (child.m_GameObject.TryGet(out var go))
                            {
                                skin = go.m_SkinnedMeshRenderer;
                            }
                            if (skin == null)
                            {
                                continue;
                            }
                            if (!skin.m_Mesh.TryGet(out var mesh))
                            {
                                continue;
                            }
                            string shapeName = mesh.FindBlendShapeNameByCRC(attribute);
                            if (shapeName == null)
                            {
                                continue;
                            }

                            return Prefix + shapeName;
                        }
                        return Prefix + attribute;
                    }

                case BindingCustomType.Renderer:
                    return "m_Materials." + CommonString.StringBuffer[0x31] + "." + CommonString.StringBuffer[0x6A] + $"[{attribute}]";

                case BindingCustomType.RendererMaterial:
                    {
                        const string Prefix = "material.";
                        if (AnimationClipConverter.UnknownPathRegex.IsMatch(path))
                        {
                            return Prefix + attribute;
                        }

                        foreach (GameObject root in Roots)
                        {
                            Transform rootTransform = root.m_Transform;
                            Transform child = rootTransform.FindChild(path);
                            if (child == null)
                            {
                                continue;
                            }

                            uint crc28 = attribute & 0xFFFFFFF;
                            Renderer renderer = null;
                            if (child.m_GameObject.TryGet(out var go))
                            {
                                renderer = (Renderer)go.m_SkinnedMeshRenderer ?? go.m_MeshRenderer;
                            }
                            if (renderer == null)
                            {
                                continue;
                            }
                            string property = renderer.FindMaterialPropertyNameByCRC28(crc28);
                            if (property == null)
                            {
                                continue;
                            }

                            if ((attribute & 0x80000000) != 0)
                            {
                                return Prefix + property;
                            }
                            char subProperty;
                            uint subPropIndex = attribute >> 28 & 3;
                            bool isRgba = (attribute & 0x40000000) != 0;
                            switch (subPropIndex)
                            {
                                case 0:
                                    subProperty = isRgba ? 'r' : 'x';
                                    break;
                                case 1:
                                    subProperty = isRgba ? 'g' : 'y';
                                    break;
                                case 2:
                                    subProperty = isRgba ? 'b' : 'z';
                                    break;

                                default:
                                    subProperty = isRgba ? 'a' : 'w';
                                    break;
                            }
                            return Prefix + property + "." + subProperty;
                        }
                        return Prefix + attribute;
                    }

                case BindingCustomType.SpriteRenderer:
                    {
                        if (attribute == 0)
                        {
                            return "m_Sprite";
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.MonoBehaviour:
                    {
                        if (attribute == CRC.CalculateDigestAscii("m_Enabled"))
                        {
                            return "m_Enabled";
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.Light:
                    {
                        string ColorR = "m_Color.r";
                        if (attribute == CRC.CalculateDigestAscii(ColorR))
                        {
                            return ColorR;
                        }
                        string ColorG = "m_Color.g";
                        if (attribute == CRC.CalculateDigestAscii(ColorG))
                        {
                            return ColorG;
                        }
                        string ColorB = "m_Color.b";
                        if (attribute == CRC.CalculateDigestAscii(ColorB))
                        {
                            return ColorB;
                        }
                        string ColorA = "m_Color.a";
                        if (attribute == CRC.CalculateDigestAscii(ColorA))
                        {
                            return ColorA;
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_CookieSize"))
                        {
                            return "m_CookieSize";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_DrawHalo"))
                        {
                            return "m_DrawHalo";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_Intensity"))
                        {
                            return "m_Intensity";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_Range"))
                        {
                            return "m_Range";
                        }
                        const string ShadowsStrength = "m_Shadows.m_Strength";
                        if (attribute == CRC.CalculateDigestAscii(ShadowsStrength))
                        {
                            return ShadowsStrength;
                        }
                        const string ShadowsBias = "m_Shadows.m_Bias";
                        if (attribute == CRC.CalculateDigestAscii(ShadowsBias))
                        {
                            return ShadowsBias;
                        }
                        const string ShadowsNormalBias = "m_Shadows.m_NormalBias";
                        if (attribute == CRC.CalculateDigestAscii(ShadowsNormalBias))
                        {
                            return ShadowsNormalBias;
                        }
                        const string ShadowsNearPlane = "m_Shadows.m_NearPlane";
                        if (attribute == CRC.CalculateDigestAscii(ShadowsNearPlane))
                        {
                            return ShadowsNearPlane;
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_SpotAngle"))
                        {
                            return "m_SpotAngle";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_ColorTemperature"))
                        {
                            return "m_ColorTemperature";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_InnerSpotAngle"))
                        {
                            return "m_InnerSpotAngle";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_BounceIntensity"))
                        {
                            return "m_BounceIntensity";
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.RendererShadows:
                    {
                        if (attribute == CRC.CalculateDigestAscii("m_ReceiveShadows"))
                        {
                            return "m_ReceiveShadows";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_SortingOrder"))
                        {
                            return "m_SortingOrder";
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.ParticleSystem:
                    return ResolveClassProperty(ClassIDType.ParticleSystem, attribute, KnownCurvePropertyPaths.ParticleSystem, "ParticleSystem")
                        ?? "ParticleSystem_" + attribute;

                case BindingCustomType.ParticleSystemForceField:
                    {
                        const string ParametersStartRange = "m_Parameters.m_StartRange";
                        if (attribute == CRC.CalculateDigestAscii(ParametersStartRange))
                        {
                            return ParametersStartRange;
                        }
                        const string ParametersEndRange = "m_Parameters.m_EndRange";
                        if (attribute == CRC.CalculateDigestAscii(ParametersEndRange))
                        {
                            return ParametersEndRange;
                        }
                        const string ParametersGravityFocus = "m_Parameters.m_GravityFocus";
                        if (attribute == CRC.CalculateDigestAscii(ParametersGravityFocus))
                        {
                            return ParametersGravityFocus;
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.RectTransform:
                    {
                        string LocalPositionZ = "m_LocalPosition.z";
                        if (attribute == CRC.CalculateDigestAscii(LocalPositionZ))
                        {
                            return LocalPositionZ;
                        }
                        string AnchoredPositionX = "m_AnchoredPosition.x";
                        if (attribute == CRC.CalculateDigestAscii(AnchoredPositionX))
                        {
                            return AnchoredPositionX;
                        }
                        string AnchoredPositionY = "m_AnchoredPosition.y";
                        if (attribute == CRC.CalculateDigestAscii(AnchoredPositionY))
                        {
                            return AnchoredPositionY;
                        }
                        string AnchorMinX = "m_AnchorMin.x";
                        if (attribute == CRC.CalculateDigestAscii(AnchorMinX))
                        {
                            return AnchorMinX;
                        }
                        string AnchorMinY = "m_AnchorMin.y";
                        if (attribute == CRC.CalculateDigestAscii(AnchorMinY))
                        {
                            return AnchorMinY;
                        }
                        string AnchorMaxX = "m_AnchorMax.x";
                        if (attribute == CRC.CalculateDigestAscii(AnchorMaxX))
                        {
                            return AnchorMaxX;
                        }
                        string AnchorMaxY = "m_AnchorMax.y";
                        if (attribute == CRC.CalculateDigestAscii(AnchorMaxY))
                        {
                            return AnchorMaxY;
                        }
                        string SizeDeltaX = "m_SizeDelta.x";
                        if (attribute == CRC.CalculateDigestAscii(SizeDeltaX))
                        {
                            return SizeDeltaX;
                        }
                        string SizeDeltaY = "m_SizeDelta.y";
                        if (attribute == CRC.CalculateDigestAscii(SizeDeltaY))
                        {
                            return SizeDeltaY;
                        }
                        string PivotX = "m_Pivot.x";
                        if (attribute == CRC.CalculateDigestAscii(PivotX))
                        {
                            return PivotX;
                        }
                        string PivotY = "m_Pivot.y";
                        if (attribute == CRC.CalculateDigestAscii(PivotY))
                        {
                            return PivotY;
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.LineRenderer:
                    // Current Unity versions only bind m_Parameters.widthMultiplier as a custom curve; old versions
                    // animate every renderer property this way, so match against the full renderer property set.
                    return ResolveClassProperty(ClassIDType.LineRenderer, attribute, KnownCurvePropertyPaths.LineRenderer, "LineRenderer")
                        ?? "LineRenderer_" + attribute;

                case BindingCustomType.TrailRenderer:
                    return ResolveClassProperty(ClassIDType.TrailRenderer, attribute, KnownCurvePropertyPaths.TrailRenderer, "TrailRenderer")
                        ?? "TrailRenderer_" + attribute;

                case BindingCustomType.PositionConstraint:
                case BindingCustomType.RotationConstraint:
                case BindingCustomType.ScaleConstraint:
                case BindingCustomType.AimConstraint:
                case BindingCustomType.ParentConstraint:
                case BindingCustomType.LookAtConstraint:
                    return ResolveClassProperty(ConstraintClassID(type), attribute, KnownCurvePropertyPaths.Constraint(type), type.ToString())
                        ?? ConstraintOrdinalAttributeName(type, attribute)
                        ?? UnknownCustomAttributeName(type, attribute);

                case BindingCustomType.Camera:
                    {
                        if (attribute == CRC.CalculateDigestAscii("field of view"))
                        {
                            return "field of view";
                        }
                        if (attribute == CRC.CalculateDigestAscii("m_FocalLength"))
                        {
                            return "m_FocalLength";
                        }
                    }
                    return UnknownCustomAttributeName(type, attribute);

                default:
                    return UnknownCustomAttributeName(type, attribute);
            }
        }

        private string ResolveClassProperty(ClassIDType classID, uint attribute, IReadOnlyList<string> knownPaths, string knownPathsKey)
        {
            return m_propertyResolver.ResolveClassProperty((int)classID, attribute, knownPaths, knownPathsKey);
        }

        private static ClassIDType ConstraintClassID(BindingCustomType type)
        {
            switch (type)
            {
                case BindingCustomType.PositionConstraint:
                    return ClassIDType.PositionConstraint;
                case BindingCustomType.RotationConstraint:
                    return ClassIDType.RotationConstraint;
                case BindingCustomType.ScaleConstraint:
                    return ClassIDType.ScaleConstraint;
                case BindingCustomType.AimConstraint:
                    return ClassIDType.AimConstraint;
                case BindingCustomType.ParentConstraint:
                    return ClassIDType.ParentConstraint;
                case BindingCustomType.LookAtConstraint:
                    return ClassIDType.LookAtConstraint;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>
        /// Ordinal constraint attribute encoding: the low nibble selects the property, bits 8 and up hold the
        /// source / offset index. Property names are the constraint components' serialized field names.
        /// Returns null for an ordinal without a known meaning.
        /// </summary>
        public static string ConstraintOrdinalAttributeName(BindingCustomType type, uint attribute)
        {
            uint property = attribute & 0xF;
            uint index = attribute >> 8;
            string source = $"m_Sources.Array.data[{index}]";
            switch (type)
            {
                case BindingCustomType.PositionConstraint:
                    return AxisConstraintOrdinal(property, source, "m_TranslationAtRest", "m_TranslationOffset", "m_AffectTranslation");
                case BindingCustomType.RotationConstraint:
                    return AxisConstraintOrdinal(property, source, "m_RotationAtRest", "m_RotationOffset", "m_AffectRotation");
                case BindingCustomType.ScaleConstraint:
                    return AxisConstraintOrdinal(property, source, "m_ScaleAtRest", "m_ScaleOffset", "m_AffectScaling");
                case BindingCustomType.AimConstraint:
                    switch (property)
                    {
                        case 0: return "m_Weight";
                        case 1: return "m_AffectRotationX";
                        case 2: return "m_AffectRotationY";
                        case 3: return "m_AffectRotationZ";
                        case 4: return "m_IsContraintActive";
                        case 5: return "m_WorldUpObject";
                        case 6: return source + ".sourceTransform";
                        case 7: return source + ".weight";
                    }
                    // TODO: ordinals 8-15 (aim/up/world-up vectors, up type, rest/offset rotation) cannot be decoded:
                    // no Unity-produced clip binding them ordinally is available; they resolve only via the CRC path match.
                    return null;
                case BindingCustomType.ParentConstraint:
                    switch (property)
                    {
                        case 0: return "m_Weight";
                        case 1: return "m_AffectTranslationX";
                        case 2: return "m_AffectTranslationY";
                        case 3: return "m_AffectTranslationZ";
                        case 4: return "m_AffectRotationX";
                        case 5: return "m_AffectRotationY";
                        case 6: return "m_AffectRotationZ";
                        case 7: return "m_IsContraintActive";
                        case 8: return $"m_TranslationOffsets.Array.data[{index}].x";
                        case 9: return $"m_TranslationOffsets.Array.data[{index}].y";
                        case 10: return $"m_TranslationOffsets.Array.data[{index}].z";
                        case 11: return $"m_RotationOffsets.Array.data[{index}].x";
                        case 12: return $"m_RotationOffsets.Array.data[{index}].y";
                        case 13: return $"m_RotationOffsets.Array.data[{index}].z";
                        case 14: return source + ".sourceTransform";
                        case 15: return source + ".weight";
                    }
                    return null;
                case BindingCustomType.LookAtConstraint:
                    switch (property)
                    {
                        case 0: return "m_Weight";
                        case 1: return "m_IsContraintActive";
                        case 2: return "m_WorldUpObject";
                        case 3: return source + ".sourceTransform";
                        case 4: return source + ".weight";
                        case 5: return "m_Roll";
                    }
                    // TODO: ordinals 6-15 (rest/offset rotation, m_UseUpObject) cannot be decoded: no Unity-produced
                    // clip binding them ordinally is available; they resolve only via the CRC path match.
                    return null;
                default:
                    return null;
            }
        }

        private static string AxisConstraintOrdinal(uint property, string source, string atRest, string offset, string affect)
        {
            switch (property)
            {
                case 0: return atRest + ".x";
                case 1: return atRest + ".y";
                case 2: return atRest + ".z";
                case 3: return "m_Weight";
                case 4: return offset + ".x";
                case 5: return offset + ".y";
                case 6: return offset + ".z";
                case 7: return affect + "X";
                case 8: return affect + "Y";
                case 9: return affect + "Z";
                case 10: return "m_IsContraintActive";
                case 11: return source + ".sourceTransform";
                case 12: return source + ".weight";
                default: return null;
            }
        }

        private static string UnknownCustomAttributeName(BindingCustomType type, uint attribute)
        {
            var typeName = Enum.GetName(typeof(BindingCustomType), type) ?? $"CustomType{(byte)type}";
            return $"unknown_{typeName}_{attribute}";
        }

        private GameObject[] Roots
        {
            get
            {
                if (!m_rootInited)
                {
                    m_roots = m_clip == null ? Array.Empty<GameObject>() : m_clip.FindRoots().ToArray();
                    m_rootInited = true;
                }
                return m_roots;
            }
        }

        private readonly AnimationClip m_clip = null;
        private readonly CurvePropertyResolver m_propertyResolver;

        private GameObject[] m_roots = null;
        private bool m_rootInited = false;
    }

    public static class CustomCurveResolverExtensions
    {
        public static Transform FindChild(this Transform transform, string path)
        {
            if (path.Length == 0)
            {
                return transform;
            }
            return transform.FindChild(path, 0);
        }

        private static Transform FindChild(this Transform transform, string path, int startIndex)
        {
            int separatorIndex = path.IndexOf('/', startIndex);
            string childName = separatorIndex == -1 ?
                path.Substring(startIndex, path.Length - startIndex) :
                path.Substring(startIndex, separatorIndex - startIndex);

            foreach (PPtr<Transform> childPtr in transform.m_Children)
            {
                if (childPtr.TryGet(out var child))
                {
                    if (child.m_GameObject.TryGet(out var childGO) && childGO.m_Name == childName)
                    {
                        return separatorIndex == -1 ? child : child.FindChild(path, separatorIndex + 1);
                    }
                }
            }
            return null;
        }

        public static string FindBlendShapeNameByCRC(this Mesh mesh, uint crc)
        {
            if (mesh.version[0] > 4 || (mesh.version[0] == 4 && mesh.version[1] >= 3))
            {
                return mesh.m_Shapes.FindShapeNameByCRC(crc);
            }
            else
            {
                foreach (var blendShape in mesh.m_Shapes.shapes)
                {
                    if (CRC.VerifyDigestUTF8(blendShape.name, crc))
                    {
                        return blendShape.name;
                    }
                }
                return null;
            }
        }

        public static string FindShapeNameByCRC(this BlendShapeData blendShapeData, uint crc)
        {
            foreach (var blendChannel in blendShapeData.channels)
            {
                if (blendChannel.nameHash == crc)
                {
                    return blendChannel.name;
                }
            }
            return null;
        }

        public static string FindMaterialPropertyNameByCRC28(this Renderer renderer, uint crc)
        {
            foreach (PPtr<Material> materialPtr in renderer.m_Materials)
            {
                if (!materialPtr.TryGet(out var material))
                {
                    continue;
                }
                string property = material.FindPropertyNameByCRC28(crc);
                if (property == null)
                {
                    continue;
                }

                return property;
            }
            return null;
        }

        public static string FindPropertyNameByCRC28(this Material material, uint crc)
        {
            foreach (var property in material.m_SavedProperties.m_TexEnvs)
            {
                string hdrName = $"{property.Key}_HDR";
                if (CRC.Verify28DigestUTF8(hdrName, crc))
                {
                    return hdrName;
                }
                string stName = $"{property.Key}_ST";
                if (CRC.Verify28DigestUTF8(stName, crc))
                {
                    return stName;
                }
                string texelName = $"{property.Key}_TexelSize";
                if (CRC.Verify28DigestUTF8(texelName, crc))
                {
                    return texelName;
                }
            }
            foreach (var property in material.m_SavedProperties.m_Floats)
            {
                if (CRC.Verify28DigestUTF8(property.Key, crc))
                {
                    return property.Key;
                }
            }
            foreach (var property in material.m_SavedProperties.m_Colors)
            {
                if (CRC.Verify28DigestUTF8(property.Key, crc))
                {
                    return property.Key;
                }
            }
            return null;
        }
    }
}