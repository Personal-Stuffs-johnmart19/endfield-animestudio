#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;
using SkiaSharp;

namespace AnimeStudio.GUI.Viewer
{
    using Vector2 = OpenTK.Mathematics.Vector2;
    using Vector3 = OpenTK.Mathematics.Vector3;

    /// <summary>An RGBA image, rows top-down.</summary>
    internal sealed record ViewerTexture(string Name, int Width, int Height, byte[] Rgba);

    /// <summary>One draw range of a mesh with its diffuse texture (index into <see cref="ViewerScene.Textures"/>, or -1).</summary>
    internal sealed record ViewerPart(int Start, int Count, int Texture)
    {
        public ViewerShading Shading { get; init; } = ViewerShading.Opaque;
        /// <summary>The iris tint of an <see cref="ViewerShading.Eye"/> part.</summary>
        public OpenTK.Mathematics.Vector3 Tint { get; init; } = OpenTK.Mathematics.Vector3.One;
    }

    /// <summary>How a part is drawn: as its texture, as a character eye, or not at all (masks and overlays).</summary>
    internal enum ViewerShading
    {
        Opaque,
        /// <summary>Character NPR eyes: a mostly transparent iris layer (premultiplied) over the eye white, tinted.</summary>
        Eye,
        /// <summary>Parts whose only texture is a mask or shadow overlay; drawing the mask as colour covers the surface.</summary>
        Hidden,
    }

    /// <summary>
    /// A mesh placed in the scene: interleaved vertices (position 3, normal 3, uv 2, colour 4) and triangle indices, drawn
    /// with <see cref="World"/>.
    /// </summary>
    internal sealed class ViewerMesh
    {
        public const int Stride = 12;
        public required string Name { get; init; }
        public required float[] Vertices { get; init; }
        public required int[] Indices { get; init; }
        public required List<ViewerPart> Parts { get; init; }
        public Matrix4 World { get; set; } = Matrix4.Identity;
        /// <summary>The converted mesh and frame this was built from (for animation), when it came from a model.</summary>
        public ImportedMesh? Source { get; init; }
        public ImportedFrame? Frame { get; init; }
        /// <summary>Drawn by its bones (vertices already in world space).</summary>
        public bool Skinned { get; init; }
        public int VertexCount => Vertices.Length / Stride;

        // GPU skinning: bind-space vertices, four bone slots per vertex (weights normalised; weightless vertices use the
        // last palette slot, the mesh's own frame) and the palette of bind pose × bone world matrices for the current pose.
        public float[]? BindVertices { get; init; }
        public int[]? SkinIndices { get; init; }
        public float[]? SkinWeights { get; init; }
        /// <summary>The frames of <see cref="Source"/>'s bones (null where a bone is missing), resolved once.</summary>
        public ImportedFrame?[]? BoneFrames { get; init; }
        public Matrix4[] Palette { get; set; } = Array.Empty<Matrix4>();
        /// <summary>Bumped whenever <see cref="Palette"/> changes, so the renderer re-uploads it.</summary>
        public int PaletteVersion { get; set; }
    }

    /// <summary>What the viewer draws: meshes with their world transforms and the textures they use. Holds no GL state.</summary>
    internal sealed class ViewerScene
    {
        public string Name { get; init; } = "";
        public List<ViewerMesh> Meshes { get; } = new();
        public List<ViewerTexture> Textures { get; } = new();
        /// <summary>Notes about content that is not drawn (for example particle systems).</summary>
        public List<string> Notes { get; } = new();

        public int TriangleCount => Meshes.Sum(m => m.Indices.Length / 3);
        public int VertexCount => Meshes.Sum(m => m.VertexCount);

        /// <summary>The world-space bounds of every vertex, or null for an empty scene.</summary>
        public (Vector3 Min, Vector3 Max)? Bounds()
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var any = false;
            foreach (var mesh in Meshes)
                for (var i = 0; i < mesh.Vertices.Length; i += ViewerMesh.Stride)
                {
                    var p = Vector3.TransformPosition(new Vector3(mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]), mesh.World);
                    min = Vector3.ComponentMin(min, p);
                    max = Vector3.ComponentMax(max, p);
                    any = true;
                }
            return any ? (min, max) : null;
        }

        /// <summary>Material texture properties taken as the diffuse (base colour) map.</summary>
        internal static readonly string[] DiffuseProperties =
            { "_MainTex", "_BaseMap", "_BaseColorMap", "_BaseTex", "_AlbedoMap", "_Albedo", "_DiffuseMap", "_ColorMap", "_MainTexture" };

        /// <summary>The texture slot mapping that makes ModelConverter put the diffuse map in slot 0.</summary>
        internal static Dictionary<string, int> DiffuseTextureSlots() => DiffuseProperties.ToDictionary(p => p, _ => 0);

        /// <summary>A scene of a converted model: every mesh at its frame's world transform, with its diffuse textures.</summary>
        public static ViewerScene FromImported(string name, IImported model)
        {
            var scene = new ViewerScene { Name = name };
            var textureIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            int TextureOf(string? materialName)
            {
                var material = materialName == null ? null : ImportedHelpers.FindMaterial(materialName, model.MaterialList);
                var slot = material?.Textures?.FirstOrDefault(t => t.Dest == 0) ?? material?.Textures?.FirstOrDefault(t => !LooksLikeDataMap(t.Name));
                if (slot?.Name == null)
                    return -1;
                if (textureIndex.TryGetValue(slot.Name, out var index))
                    return index;
                var imported = ImportedHelpers.FindTexture(slot.Name, model.TextureList);
                var texture = imported == null ? null : Decode(slot.Name, imported.Data);
                textureIndex[slot.Name] = index = texture == null ? -1 : scene.Textures.Count;
                if (texture != null)
                    scene.Textures.Add(texture);
                return index;
            }
            ViewerPart PartOf(int start, int count, string? materialName)
            {
                var material = materialName == null ? null : ImportedHelpers.FindMaterial(materialName, model.MaterialList);
                var texture = TextureOf(materialName);
                var diffuse = material?.Textures?.FirstOrDefault(t => t.Dest == 0)?.Name;
                // A mask or shadow overlay as the only texture (eye-white shadow, decals) is not colour: skip the part.
                if (diffuse != null && LooksLikeDataMap(Path.GetFileNameWithoutExtension(diffuse)))
                    return new ViewerPart(start, count, texture) { Shading = ViewerShading.Hidden };
                if (material?.ShaderName is { } shader && shader.EndsWith("_Eye", StringComparison.OrdinalIgnoreCase) && material.Colors.Any(c => c.Key.StartsWith("_Eye", StringComparison.Ordinal)))
                {
                    // Endfield eyes (HGRP/CharacterNPR_Eye): the iris tint is the scattering colour (HDR, normalised here).
                    var tint = material.Colors.TryGetValue("_EyeScatteringColor", out var s) ? new Vector3(s.R, s.G, s.B) : Vector3.One;
                    if (material.Colors.TryGetValue("_EyeTintColor", out var t))
                        tint *= new Vector3(t.R, t.G, t.B);
                    var peak = MathF.Max(tint.X, MathF.Max(tint.Y, tint.Z));
                    return new ViewerPart(start, count, texture) { Shading = ViewerShading.Eye, Tint = peak > 0 ? tint / peak : Vector3.One };
                }
                return new ViewerPart(start, count, texture);
            }

            // Models carry LOD copies (…/lod0/…, …_lod1); draw only the most detailed level present.
            int Lod(ImportedMesh m) => m.Path != null && LodPattern.Match(m.Path) is { Success: true } l ? int.Parse(l.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
            var lods = model.MeshList.Select(Lod).Where(l => l >= 0).ToList();
            var bestLod = lods.Count > 0 ? lods.Min() : -1;
            foreach (var mesh in model.MeshList)
            {
                if (bestLod >= 0 && Lod(mesh) > bestLod)
                    continue;
                var frame = mesh.Frame ?? (model.RootFrame == null ? null : model.RootFrame.FindFrameByPath(mesh.Path));
                var vertices = new float[mesh.VertexList.Count * ViewerMesh.Stride];
                for (var v = 0; v < mesh.VertexList.Count; v++)
                {
                    var vertex = mesh.VertexList[v];
                    var o = v * ViewerMesh.Stride;
                    vertices[o] = vertex.Vertex.X;
                    vertices[o + 1] = vertex.Vertex.Y;
                    vertices[o + 2] = vertex.Vertex.Z;
                    vertices[o + 3] = vertex.Normal.X;
                    vertices[o + 4] = vertex.Normal.Y;
                    vertices[o + 5] = vertex.Normal.Z;
                    if (vertex.UV is { Length: > 0 } uv && uv[0] is { Length: >= 2 } uv0)
                    {
                        vertices[o + 6] = uv0[0];
                        vertices[o + 7] = uv0[1];
                    }
                    var color = mesh.hasColor ? vertex.Color : new Color(1, 1, 1, 1);
                    vertices[o + 8] = color.R;
                    vertices[o + 9] = color.G;
                    vertices[o + 10] = color.B;
                    vertices[o + 11] = color.A;
                }
                var indices = new List<int>();
                var parts = new List<ViewerPart>();
                foreach (var submesh in mesh.SubmeshList)
                {
                    var start = indices.Count;
                    foreach (var face in submesh.FaceList)
                        foreach (var index in face.VertexIndices)
                            indices.Add(submesh.BaseVertex + index);
                    parts.Add(PartOf(start, indices.Count - start, submesh.Material));
                }
                var world = frame == null ? Matrix4.Identity : WorldOf(frame);
                var skinned = model.RootFrame != null && ViewerSkinning.IsSkinned(mesh);
                float[]? bind = null;
                int[]? skinIndices = null;
                float[]? skinWeights = null;
                ImportedFrame?[]? boneFrames = null;
                var palette = Array.Empty<Matrix4>();
                if (skinned)
                {
                    bind = (float[])vertices.Clone();
                    boneFrames = mesh.BoneList.Select(b => b.Path == null ? null : model.RootFrame!.FindFrameByPath(b.Path)).ToArray();
                    (skinIndices, skinWeights) = ViewerSkinning.Influences(mesh);
                    palette = Palette(mesh, boneFrames, frame, WorldOf);
                    // As Unity draws it: bind pose × the bones' current world, in world space (kept on the CPU for bounds).
                    ViewerSkinning.Apply(mesh, palette[..^1], world, vertices);
                    world = Matrix4.Identity;
                }
                scene.Meshes.Add(new ViewerMesh
                {
                    Name = mesh.Path ?? "Mesh",
                    Vertices = vertices,
                    Indices = indices.ToArray(),
                    Parts = parts,
                    World = world,
                    Source = mesh,
                    Frame = frame,
                    Skinned = skinned,
                    BindVertices = bind,
                    SkinIndices = skinIndices,
                    SkinWeights = skinWeights,
                    BoneFrames = boneFrames,
                    Palette = palette,
                });
            }
            if (scene.Meshes.All(m => m.Vertices.Length == 0 || NormalsMissing(m)))
                foreach (var mesh in scene.Meshes)
                    ComputeNormals(mesh);
            return scene;
        }

        private static readonly System.Text.RegularExpressions.Regex LodPattern = new(@"(?i)(?:^|[/_ ])lod(\d+)(?:$|[/_ ])");

        /// <summary>Bind pose × bone world for each bone of a skinned mesh, with the given frame-to-world function.</summary>
        internal static Matrix4[] SkinMatrices(ImportedFrame root, ImportedMesh mesh, Func<ImportedFrame, Matrix4> world)
        {
            var result = new Matrix4[mesh.BoneList.Count];
            for (var b = 0; b < result.Length; b++)
            {
                var bone = mesh.BoneList[b];
                var frame = bone.Path == null ? null : root.FindFrameByPath(bone.Path);
                result[b] = frame == null ? (mesh.Frame == null ? Matrix4.Identity : world(mesh.Frame)) : ViewerSkinning.ToRowMatrix(bone.Matrix) * world(frame);
            }
            return result;
        }

        /// <summary>
        /// The skinning palette of a mesh: bind pose × bone world per bone (resolved frames), then the mesh's own frame world
        /// as the last slot for weightless vertices.
        /// </summary>
        internal static Matrix4[] Palette(ImportedMesh mesh, ImportedFrame?[] boneFrames, ImportedFrame? meshFrame, Func<ImportedFrame, Matrix4> world)
        {
            var fallback = meshFrame == null ? Matrix4.Identity : world(meshFrame);
            var result = new Matrix4[boneFrames.Length + 1];
            for (var b = 0; b < boneFrames.Length; b++)
                result[b] = boneFrames[b] is { } frame ? ViewerSkinning.ToRowMatrix(mesh.BoneList[b].Matrix) * world(frame) : fallback;
            result[^1] = fallback;
            return result;
        }

        /// <summary>The world matrix of a frame (row-vector convention: scale, rotation, translation, then the parent's).</summary>
        internal static Matrix4 WorldOf(ImportedFrame frame)
        {
            var world = Matrix4.Identity;
            for (var f = frame; f != null; f = f.Parent)
            {
                var local = Matrix4.CreateScale(f.LocalScale.X, f.LocalScale.Y, f.LocalScale.Z)
                    * Matrix4.CreateFromQuaternion(new OpenTK.Mathematics.Quaternion(f.LocalRotation.X, f.LocalRotation.Y, f.LocalRotation.Z, f.LocalRotation.W))
                    * Matrix4.CreateTranslation(f.LocalPosition.X, f.LocalPosition.Y, f.LocalPosition.Z);
                world *= local;
            }
            return world;
        }

        /// <summary>A scene of a single Mesh asset in its own space (no materials).</summary>
        public static ViewerScene FromMesh(Mesh mesh)
        {
            var scene = new ViewerScene { Name = mesh.m_Name ?? "Mesh" };
            var count = mesh.m_VertexCount;
            if (count <= 0 || mesh.m_Vertices == null || mesh.m_Vertices.Length < count * 3)
                return scene;
            int Dim(float[]? data) => data == null || data.Length == 0 || data.Length % count != 0 ? 0 : data.Length / count;
            var pd = Dim(mesh.m_Vertices);
            var nd = Dim(mesh.m_Normals);
            var ud = Dim(mesh.m_UV0);
            var cd = Dim(mesh.m_Colors);
            var vertices = new float[count * ViewerMesh.Stride];
            for (var v = 0; v < count; v++)
            {
                var o = v * ViewerMesh.Stride;
                for (var c = 0; c < 3; c++)
                    vertices[o + c] = mesh.m_Vertices[v * pd + c];
                if (nd >= 3)
                    for (var c = 0; c < 3; c++)
                        vertices[o + 3 + c] = mesh.m_Normals![v * nd + c];
                if (ud >= 2)
                {
                    vertices[o + 6] = mesh.m_UV0![v * ud];
                    vertices[o + 7] = mesh.m_UV0[v * ud + 1];
                }
                for (var c = 0; c < 4; c++)
                    vertices[o + 8 + c] = cd >= 4 ? mesh.m_Colors![v * cd + c] : cd == 3 && c < 3 ? mesh.m_Colors![v * 3 + c] : 1f;
            }
            var viewerMesh = new ViewerMesh
            {
                Name = scene.Name,
                Vertices = vertices,
                Indices = mesh.m_Indices.Select(i => (int)i).Where(i => i < count).ToArray(),
                Parts = new List<ViewerPart>(),
            };
            viewerMesh.Parts.Add(new ViewerPart(0, viewerMesh.Indices.Length - viewerMesh.Indices.Length % 3, -1));
            if (nd < 3)
                ComputeNormals(viewerMesh);
            scene.Meshes.Add(viewerMesh);
            return scene;
        }

        /// <summary>A scene of a Wavefront OBJ file (positions, texture coordinates, normals; polygons are fanned into triangles).</summary>
        public static ViewerScene FromObj(string path)
        {
            var positions = new List<Vector3>();
            var uvs = new List<Vector2>();
            var normals = new List<Vector3>();
            var vertices = new List<float>();
            var indices = new List<int>();
            var lookup = new Dictionary<(int, int, int), int>();
            var hasNormals = false;
            static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
            static int Index(string s, int count) => string.IsNullOrEmpty(s) ? -1 : int.Parse(s, CultureInfo.InvariantCulture) is var i && i < 0 ? count + i : i - 1;
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                switch (parts[0])
                {
                    case "v" when parts.Length >= 4:
                        positions.Add(new Vector3(F(parts[1]), F(parts[2]), F(parts[3])));
                        break;
                    case "vt" when parts.Length >= 3:
                        uvs.Add(new Vector2(F(parts[1]), F(parts[2])));
                        break;
                    case "vn" when parts.Length >= 4:
                        normals.Add(new Vector3(F(parts[1]), F(parts[2]), F(parts[3])));
                        break;
                    case "f" when parts.Length >= 4:
                        var face = new List<int>();
                        foreach (var corner in parts.Skip(1))
                        {
                            var ids = corner.Split('/');
                            var key = (Index(ids[0], positions.Count), ids.Length > 1 ? Index(ids[1], uvs.Count) : -1, ids.Length > 2 ? Index(ids[2], normals.Count) : -1);
                            if (key.Item1 < 0 || key.Item1 >= positions.Count)
                                throw new InvalidDataException($"OBJ face refers to missing vertex in: {line}");
                            if (!lookup.TryGetValue(key, out var vertex))
                            {
                                vertex = vertices.Count / ViewerMesh.Stride;
                                lookup[key] = vertex;
                                var p = positions[key.Item1];
                                var n = key.Item3 >= 0 && key.Item3 < normals.Count ? normals[key.Item3] : Vector3.Zero;
                                var t = key.Item2 >= 0 && key.Item2 < uvs.Count ? uvs[key.Item2] : Vector2.Zero;
                                hasNormals |= key.Item3 >= 0;
                                vertices.AddRange(new[] { p.X, p.Y, p.Z, n.X, n.Y, n.Z, t.X, t.Y, 1f, 1f, 1f, 1f });
                            }
                            face.Add(vertex);
                        }
                        for (var i = 1; i + 1 < face.Count; i++)
                            indices.AddRange(new[] { face[0], face[i], face[i + 1] });
                        break;
                }
            }
            var scene = new ViewerScene { Name = Path.GetFileName(path) };
            var mesh = new ViewerMesh { Name = scene.Name, Vertices = vertices.ToArray(), Indices = indices.ToArray(), Parts = new List<ViewerPart> { new(0, indices.Count, -1) } };
            if (!hasNormals)
                ComputeNormals(mesh);
            scene.Meshes.Add(mesh);
            return scene;
        }

        private static bool NormalsMissing(ViewerMesh mesh)
        {
            for (var i = 3; i < mesh.Vertices.Length; i += ViewerMesh.Stride)
                if (mesh.Vertices[i] != 0 || mesh.Vertices[i + 1] != 0 || mesh.Vertices[i + 2] != 0)
                    return false;
            return true;
        }

        /// <summary>Smooth normals from the triangles, for meshes without stored normals.</summary>
        internal static void ComputeNormals(ViewerMesh mesh)
        {
            var count = mesh.VertexCount;
            var sums = new Vector3[count];
            Vector3 P(int i) => new(mesh.Vertices[i * ViewerMesh.Stride], mesh.Vertices[i * ViewerMesh.Stride + 1], mesh.Vertices[i * ViewerMesh.Stride + 2]);
            for (var i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                int a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
                if (a >= count || b >= count || c >= count)
                    continue;
                var normal = Vector3.Cross(P(b) - P(a), P(c) - P(a));
                sums[a] += normal;
                sums[b] += normal;
                sums[c] += normal;
            }
            for (var v = 0; v < count; v++)
            {
                var n = sums[v].LengthSquared > 0 ? sums[v].Normalized() : Vector3.UnitY;
                mesh.Vertices[v * ViewerMesh.Stride + 3] = n.X;
                mesh.Vertices[v * ViewerMesh.Stride + 4] = n.Y;
                mesh.Vertices[v * ViewerMesh.Stride + 5] = n.Z;
            }
        }

        private static bool LooksLikeDataMap(string? name) =>
            name != null && System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)(normal|_n\b|_nrm|_nm\b|mask|_m\b|_mra|_orm|rough|metal|_ao\b|emiss|_e\b)");

        /// <summary>Decodes an image file (PNG, JPEG, ...) into a top-down RGBA texture, or null when it does not decode.</summary>
        internal static ViewerTexture? Decode(string name, byte[] data)
        {
            using var bitmap = SKBitmap.Decode(data);
            return bitmap == null ? null : FromBitmap(name, bitmap);
        }

        internal static ViewerTexture FromBitmap(string name, SKBitmap bitmap)
        {
            using var rgba = bitmap.ColorType == SKColorType.Rgba8888 ? null : bitmap.Copy(SKColorType.Rgba8888);
            var source = rgba ?? bitmap;
            var bytes = new byte[source.Width * source.Height * 4];
            for (var y = 0; y < source.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(source.GetPixels() + y * source.RowBytes, bytes, y * source.Width * 4, source.Width * 4);
            return new ViewerTexture(name, source.Width, source.Height, bytes);
        }
    }
}
