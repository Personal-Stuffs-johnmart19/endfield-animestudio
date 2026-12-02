#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>
    /// Endfield's MultiCollider (class 135183052) is an engine component a stock editor cannot load, so a prefab or scene
    /// would lose its collision. Each sub-collider becomes a child GameObject at the sub-collider's local position, rotation
    /// and scale, with the standard collider of its kind; the MultiCollider itself is left out.
    /// </summary>
    internal static class UnityMultiCollider
    {
        public const int ClassId = 135183052;

        /// <summary>The replacement documents of one MultiCollider, and the child transforms its owner gains.</summary>
        public sealed record Replacement(string Yaml, List<long> ChildTransforms, int Colliders, List<string> Skipped);

        /// <param name="collider">The MultiCollider's type tree.</param>
        /// <param name="pathId">Its path ID, the seed of the new objects' fileIDs.</param>
        /// <param name="owner">The owning GameObject's fileID.</param>
        /// <param name="ownerTransform">The owning GameObject's Transform fileID.</param>
        /// <param name="layer">The owner's layer, kept on the children.</param>
        /// <param name="reference">Writes a PPtr (the mesh) as a Unity reference.</param>
        public static Replacement Convert(TypeTreeValue collider, long pathId, long owner, long ownerTransform, long layer,
            Func<TypeTreeValue, UnityReference> reference)
        {
            var yaml = new StringBuilder();
            var children = new List<long>();
            var skipped = new List<string>();
            var enabled = collider["m_Enabled"]?.Value is not (byte)0 and not false;
            var trigger = Flag(collider["m_IsTrigger"]);
            var material = collider["m_Material"] is { IsPPtr: true } m ? reference(m).ToString() : "{fileID: 0}";
            var index = 0;
            foreach (var (list, kind) in new[] { ("m_MeshColliders", "Mesh"), ("m_ConvexMeshColliders", "ConvexMesh"), ("m_BoxColliders", "Box"),
                         ("m_CapsuleColliders", "Capsule"), ("m_SphereColliders", "Sphere") })
            {
                if (collider[list] is not { Kind: TypeTreeValueKind.Array } entries)
                    continue;
                foreach (var entry in entries.Children)
                {
                    index++;
                    var body = Collider(kind, entry, trigger || Flag(entry["isTrigger"]), enabled, material, reference);
                    if (body == null)
                    {
                        skipped.Add($"{kind} collider {index}: fields {string.Join(", ", entry.Children.Select(c => c.Name))}");
                        continue;
                    }
                    var gameObject = Id(pathId, index, 1);
                    var transform = Id(pathId, index, 2);
                    var component = Id(pathId, index, 3);
                    children.Add(transform);
                    yaml.Append($"--- !u!1 &{gameObject}\nGameObject:\n  m_ObjectHideFlags: 0\n  serializedVersion: 6\n  m_Component:\n")
                        .Append($"  - component: {{fileID: {transform}}}\n  - component: {{fileID: {component}}}\n")
                        .Append($"  m_Layer: {layer}\n  m_Name: MultiCollider {kind} {index}\n  m_TagString: Untagged\n  m_Icon: {{fileID: 0}}\n")
                        .Append("  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n  m_IsActive: 1\n");
                    yaml.Append($"--- !u!4 &{transform}\nTransform:\n  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {gameObject}}}\n")
                        .Append($"  m_LocalRotation: {Vector(entry["rotation"], "x", "y", "z", "w", 0, 0, 0, 1)}\n")
                        .Append($"  m_LocalPosition: {Vector(entry["position"], "x", "y", "z", null, 0, 0, 0, 0)}\n")
                        .Append($"  m_LocalScale: {Vector(entry["scale"], "x", "y", "z", null, 1, 1, 1, 0)}\n")
                        .Append($"  m_Children: []\n  m_Father: {{fileID: {ownerTransform}}}\n  m_RootOrder: {children.Count - 1}\n")
                        .Append("  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n");
                    yaml.Append(body.Replace("{GO}", gameObject.ToString(CultureInfo.InvariantCulture)).Replace("{ID}", component.ToString(CultureInfo.InvariantCulture)));
                }
            }
            return new Replacement(yaml.ToString(), children, children.Count, skipped);
        }

        /// <summary>A stock collider document, or null when the sub-collider's fields are not recognised.</summary>
        private static string? Collider(string kind, TypeTreeValue entry, bool trigger, bool enabled, string material, Func<TypeTreeValue, UnityReference> reference)
        {
            var common = $"  m_ObjectHideFlags: 0\n  m_GameObject: {{fileID: {{GO}}}}\n  m_Material: {material}\n  m_IsTrigger: {(trigger ? 1 : 0)}\n  m_Enabled: {(enabled ? 1 : 0)}\n";
            switch (kind)
            {
                case "Mesh":
                case "ConvexMesh":
                    if (entry["mesh"] is not { IsPPtr: true } mesh)
                        return null;
                    return "--- !u!64 &{ID}\nMeshCollider:\n" + common +
                        $"  serializedVersion: 4\n  m_Convex: {(kind == "ConvexMesh" ? 1 : 0)}\n  m_CookingOptions: 30\n  m_Mesh: {reference(mesh)}\n";
                case "Box" when entry["size"] != null || entry["extents"] != null:
                    var size = entry["size"] is { } s ? Vector(s, "x", "y", "z", null, 1, 1, 1, 0) : Doubled(entry["extents"]!);
                    return "--- !u!65 &{ID}\nBoxCollider:\n" + common + $"  serializedVersion: 2\n  m_Size: {size}\n  m_Center: {Vector(entry["center"], "x", "y", "z", null, 0, 0, 0, 0)}\n";
                case "Capsule" when entry["radius"] != null && entry["height"] != null:
                    return "--- !u!136 &{ID}\nCapsuleCollider:\n" + common +
                        $"  m_Radius: {Number(entry["radius"])}\n  m_Height: {Number(entry["height"])}\n  m_Direction: {Number(entry["direction"], 1)}\n" +
                        $"  m_Center: {Vector(entry["center"], "x", "y", "z", null, 0, 0, 0, 0)}\n";
                case "Sphere" when entry["radius"] != null:
                    return "--- !u!135 &{ID}\nSphereCollider:\n" + common +
                        $"  serializedVersion: 2\n  m_Radius: {Number(entry["radius"])}\n  m_Center: {Vector(entry["center"], "x", "y", "z", null, 0, 0, 0, 0)}\n";
                default:
                    return null;
            }
        }

        private static bool Flag(TypeTreeValue? value) => value?.Value is true or (byte)1 or 1 or (uint)1;

        /// <summary>Deterministic fileIDs for the new objects, distinct from the bundle's path IDs in practice.</summary>
        internal static long Id(long pathId, int index, int part)
        {
            var hash = System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes($"multicollider|{pathId}|{index}|{part}"));
            return BitConverter.ToInt64(hash, 0) & long.MaxValue;
        }

        private static string Number(TypeTreeValue? value, double fallback = 0) =>
            value?.Kind == TypeTreeValueKind.Scalar ? UnityYamlWriter.Scalar(value.Value) : fallback.ToString(CultureInfo.InvariantCulture);

        private static string Vector(TypeTreeValue? value, string a, string b, string c, string? d, double fa, double fb, double fc, double fd)
        {
            string Part(string name, double fallback) => value?[name] is { Kind: TypeTreeValueKind.Scalar } part
                ? UnityYamlWriter.Scalar(part.Value) : fallback.ToString(CultureInfo.InvariantCulture);
            return d == null
                ? $"{{{a}: {Part(a, fa)}, {b}: {Part(b, fb)}, {c}: {Part(c, fc)}}}"
                : $"{{{a}: {Part(a, fa)}, {b}: {Part(b, fb)}, {c}: {Part(c, fc)}, {d}: {Part(d, fd)}}}";
        }

        private static string Doubled(TypeTreeValue extents)
        {
            string Part(string name) => extents[name] is { Kind: TypeTreeValueKind.Scalar } part
                ? (System.Convert.ToDouble(part.Value, CultureInfo.InvariantCulture) * 2).ToString("R", CultureInfo.InvariantCulture) : "1";
            return $"{{x: {Part("x")}, y: {Part("y")}, z: {Part("z")}}}";
        }
    }
}
