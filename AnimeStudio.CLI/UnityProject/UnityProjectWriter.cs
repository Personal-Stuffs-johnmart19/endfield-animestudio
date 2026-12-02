#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>
    /// Writes loaded Unity serialized files into a Unity project's Assets folder: native objects as YAML assets read
    /// through their type trees, GameObject hierarchies as prefabs (or a scene for scene files), and textures, audio,
    /// fonts, text, shaders and video as importable files. Every asset gets a .meta with a GUID derived from its
    /// serialized file and path ID, so bundles written in separate runs still reference each other.
    /// </summary>
    internal sealed class UnityProjectWriter
    {
        public sealed class Summary
        {
            public int Files;
            public int Objects;
            public int Prefabs;
            public int Scenes;
            public int Partial;
            public int Skipped;
            public int Unresolved;
            public int FailedFiles;
            public int ConvertedColliders;
            public readonly List<string> Problems = new();
        }

        private const string DefaultResourcesGuid = "0000000000000000e000000000000000";
        private const string BuiltinExtraGuid = "0000000000000000f000000000000000";

        private static readonly HashSet<ClassIDType> SkippedClasses = new()
        {
            ClassIDType.AssetBundle, ClassIDType.PreloadData, ClassIDType.AssetBundleManifest, ClassIDType.ResourceManager,
            ClassIDType.MonoScript, ClassIDType.SpriteAtlas,
        };

        // Scene singletons: their presence marks a scene file, and they are written into its .unity.
        private static readonly HashSet<int> SceneSettingsClasses = new() { 29, 104, 157, 196 };

        private readonly string _projectRoot;
        private readonly string _assetsFolder;
        private readonly Dictionary<SerializedFile, Hierarchy> _hierarchies = new();
        // Objects this writer adds to a prefab or scene (MultiCollider replacements), referenced by local fileID.
        private readonly HashSet<long> _synthetic = new();
        public Summary Result { get; } = new();

        /// <param name="projectRoot">The Unity project folder (holding Assets, Packages and ProjectSettings).</param>
        /// <param name="assetsFolder">The folder under Assets to write into, for example "Endfield".</param>
        public UnityProjectWriter(string projectRoot, string assetsFolder)
        {
            _projectRoot = Path.GetFullPath(projectRoot);
            _assetsFolder = assetsFolder;
        }

        private sealed class Hierarchy
        {
            public readonly Dictionary<long, long> ComponentOwner = new();
            public readonly Dictionary<long, long> RootOf = new();
            public readonly Dictionary<long, long> TransformOf = new();
            public bool IsScene;
        }

        private Hierarchy HierarchyOf(SerializedFile file)
        {
            if (_hierarchies.TryGetValue(file, out var cached))
                return cached;
            var hierarchy = new Hierarchy
            {
                IsScene = file.Objects.Any(o => SceneSettingsClasses.Contains((int)o.type)),
            };
            var transformOwner = new Dictionary<long, long>();
            var fatherOf = new Dictionary<long, long>();
            var transformOf = new Dictionary<long, long>();
            foreach (var gameObject in file.Objects.OfType<GameObject>())
            {
                hierarchy.ComponentOwner[gameObject.m_PathID] = gameObject.m_PathID;
                foreach (var component in gameObject.m_Components ?? new List<PPtr<Component>>())
                {
                    if (component.m_FileID != 0)
                        continue;
                    hierarchy.ComponentOwner[component.m_PathID] = gameObject.m_PathID;
                    if (file.ObjectsDic.TryGetValue(component.m_PathID, out var target) && target is Transform)
                    {
                        transformOwner[component.m_PathID] = gameObject.m_PathID;
                        transformOf[gameObject.m_PathID] = component.m_PathID;
                    }
                }
            }
            foreach (var transform in file.Objects.OfType<Transform>())
                if (transform.m_Father is { m_FileID: 0, m_PathID: not 0 } father)
                    fatherOf[transform.m_PathID] = father.m_PathID;
            foreach (var gameObject in hierarchy.ComponentOwner.Values.Distinct())
            {
                var root = gameObject;
                if (transformOf.TryGetValue(gameObject, out var transform))
                {
                    var seen = new HashSet<long>();
                    while (fatherOf.TryGetValue(transform, out var father) && seen.Add(father) && transformOwner.TryGetValue(father, out var owner))
                    {
                        transform = father;
                        root = owner;
                    }
                }
                hierarchy.RootOf[gameObject] = root;
            }
            foreach (var (gameObject, transform) in transformOf)
                hierarchy.TransformOf[gameObject] = transform;
            _hierarchies[file] = hierarchy;
            return hierarchy;
        }

        /// <summary>Where an object lives in the project: the output file key, its GUID and the object's fileID there.</summary>
        private readonly record struct Location(string Key, string Guid, long FileId, int Type);

        private Location? Locate(AnimeStudio.Object target)
        {
            var file = target.assetsFile;
            if (target is MonoScript script)
            {
                if (string.IsNullOrEmpty(script.m_ClassName) || string.IsNullOrEmpty(script.m_AssemblyName))
                    return null;
                return new Location("assembly:" + script.m_AssemblyName, UnityProjectIds.AssemblyGuid(script.m_AssemblyName),
                    UnityProjectIds.ScriptFileId(script.m_Namespace, script.m_ClassName), 3);
            }
            if (SkippedClasses.Contains(target.type))
                return null;
            var hierarchy = HierarchyOf(file);
            if (hierarchy.ComponentOwner.TryGetValue(target.m_PathID, out var owner) || SceneSettingsClasses.Contains((int)target.type) && hierarchy.IsScene)
            {
                if (hierarchy.IsScene)
                    return new Location("scene:" + file.fileName, UnityProjectIds.SceneGuid(file.fileName), target.m_PathID, 3);
                var root = hierarchy.RootOf.TryGetValue(owner, out var r) ? r : owner;
                return new Location($"prefab:{file.fileName}:{root}", UnityProjectIds.AssetGuid(file.fileName, root), target.m_PathID, 3);
            }
            var kind = AssetKind.Of(target);
            return new Location($"asset:{file.fileName}:{target.m_PathID}", UnityProjectIds.AssetGuid(file.fileName, target.m_PathID), kind.MainFileId, kind.Imported ? 3 : 2);
        }

        private UnityReference Resolve(TypeTreeValue pptr, SerializedFile from, string currentKey)
        {
            var fileId = (int)pptr.Children[0].AsInt64();
            var pathId = pptr.Children[1].AsInt64();
            if (pathId == 0)
                return UnityReference.None;
            if (fileId == 0 && _synthetic.Contains(pathId))
                return new UnityReference(pathId);
            if (fileId > 0 && fileId <= from.m_Externals.Count)
            {
                var external = from.m_Externals[fileId - 1].fileName ?? "";
                var name = Path.GetFileName(external.Replace('\\', '/'));
                if (name.Equals("unity default resources", StringComparison.OrdinalIgnoreCase))
                    return new UnityReference(pathId, DefaultResourcesGuid, 0);
                if (name.Equals("unity_builtin_extra", StringComparison.OrdinalIgnoreCase))
                    return new UnityReference(pathId, BuiltinExtraGuid, 0);
            }
            var pointer = new PPtr<AnimeStudio.Object>(fileId, pathId, from);
            if (!pointer.TryGet(out var target))
            {
                Result.Unresolved++;
                return UnityReference.None;
            }
            var location = Locate(target);
            if (location == null)
                return UnityReference.None;
            return location.Value.Key == currentKey
                ? new UnityReference(location.Value.FileId)
                : new UnityReference(location.Value.FileId, location.Value.Guid, location.Value.Type);
        }

        /// <summary>Writes the given serialized files (not their loaded dependencies).</summary>
        public void Write(IEnumerable<SerializedFile> files)
        {
            foreach (var file in files)
            {
                try
                {
                    WriteFile(file);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Result.FailedFiles++;
                    Result.Problems.Add($"{file.fileName}: {e.Message}");
                }
            }
        }

        private void WriteFile(SerializedFile file)
        {
            var hierarchy = HierarchyOf(file);
            var bundle = file.Objects.OfType<AssetBundle>().FirstOrDefault();
            var folderName = SafeName(string.IsNullOrWhiteSpace(bundle?.m_Name) ? file.fileName : bundle!.m_Name);
            var folder = Path.Combine(_projectRoot, "Assets", _assetsFolder, folderName);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var prefabs = new SortedDictionary<long, List<AnimeStudio.Object>>();
            var scene = new List<AnimeStudio.Object>();
            foreach (var obj in file.Objects.OrderBy(o => o.m_PathID))
            {
                if (SkippedClasses.Contains(obj.type))
                    continue;
                if (hierarchy.ComponentOwner.TryGetValue(obj.m_PathID, out var owner))
                {
                    if (hierarchy.IsScene)
                        scene.Add(obj);
                    else
                    {
                        var root = hierarchy.RootOf.TryGetValue(owner, out var r) ? r : owner;
                        if (!prefabs.TryGetValue(root, out var members))
                            prefabs[root] = members = new List<AnimeStudio.Object>();
                        members.Add(obj);
                    }
                    continue;
                }
                if (hierarchy.IsScene && SceneSettingsClasses.Contains((int)obj.type))
                {
                    scene.Add(obj);
                    continue;
                }
                WriteAsset(obj, folder, usedNames);
            }

            foreach (var (root, members) in prefabs)
            {
                var rootName = file.ObjectsDic.TryGetValue(root, out var rootObject) && rootObject is GameObject go ? go.m_Name : "Prefab";
                var path = UniquePath(folder, "Prefab", rootName, ".prefab", usedNames);
                var key = $"prefab:{file.fileName}:{root}";
                if (WriteYamlFile(path, members, file, key))
                {
                    WriteMeta(path, UnityProjectIds.AssetGuid(file.fileName, root), "PrefabImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                    Result.Prefabs++;
                }
            }
            if (scene.Count > 0)
            {
                var path = UniquePath(folder, "Scene", folderName, ".unity", usedNames);
                if (WriteYamlFile(path, scene, file, "scene:" + file.fileName))
                {
                    WriteMeta(path, UnityProjectIds.SceneGuid(file.fileName), "DefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                    Result.Scenes++;
                }
            }
        }

        private bool WriteYamlFile(string path, IReadOnlyList<AnimeStudio.Object> objects, SerializedFile file, string key)
        {
            var text = new StringWriter();
            text.NewLine = "\n";
            text.Write(UnityYamlWriter.Header);
            var writer = new UnityYamlWriter(text, pptr => Resolve(pptr, file, key));
            var trees = objects.Select(obj => (Object: obj, Tree: ReadTree(obj))).Where(t => t.Tree != null).ToList();
            var replaced = ConvertMultiColliders(trees!, file, key, out var replacementYaml);
            var written = 0;
            foreach (var (obj, tree) in trees)
            {
                if (replaced.Contains(obj.m_PathID))
                    continue;
                writer.WriteDocument((int)obj.type, obj.m_PathID, tree!);
                written++;
                Result.Objects++;
            }
            if (written == 0)
                return false;
            text.Write(replacementYaml);
            WriteText(path, text.ToString());
            return true;
        }

        /// <summary>
        /// Replaces each MultiCollider of a prefab or scene with child GameObjects carrying stock colliders: drops it from its
        /// owner's component list and adds the children to the owner's Transform. Returns the replaced path IDs.
        /// </summary>
        private HashSet<long> ConvertMultiColliders(List<(AnimeStudio.Object Object, TypeTreeValue Tree)> trees, SerializedFile file, string key, out string yaml)
        {
            var replaced = new HashSet<long>();
            var output = new StringBuilder();
            var byId = trees.ToDictionary(t => t.Object.m_PathID, t => t.Tree);
            var hierarchy = HierarchyOf(file);
            var newChildren = new Dictionary<long, List<long>>();
            foreach (var (obj, tree) in trees)
            {
                if ((int)obj.type != UnityMultiCollider.ClassId || tree["m_GameObject"] is not { IsPPtr: true } ownerRef)
                    continue;
                var owner = ownerRef.Children[1].AsInt64();
                if (!hierarchy.TransformOf.TryGetValue(owner, out var ownerTransform) || !byId.ContainsKey(ownerTransform) || !byId.TryGetValue(owner, out var ownerTree))
                    continue;
                var layer = ownerTree["m_Layer"]?.AsInt64() ?? 0;
                var replacement = UnityMultiCollider.Convert(tree, obj.m_PathID, owner, ownerTransform, layer, pptr => Resolve(pptr, file, key));
                foreach (var note in replacement.Skipped.Take(Math.Max(0, 200 - Result.Problems.Count)))
                    Result.Problems.Add($"{file.fileName} MultiCollider {obj.m_PathID}: {note} not converted");
                replaced.Add(obj.m_PathID);
                output.Append(replacement.Yaml);
                Result.ConvertedColliders += replacement.Colliders;
                if (!newChildren.TryGetValue(ownerTransform, out var list))
                    newChildren[ownerTransform] = list = new List<long>();
                list.AddRange(replacement.ChildTransforms);
                // The owner no longer lists the MultiCollider.
                if (ownerTree["m_Component"] is { Kind: TypeTreeValueKind.Array } components)
                    components.Children.RemoveAll(pair => pair["component"] is { IsPPtr: true } c && c.Children[1].AsInt64() == obj.m_PathID);
            }
            foreach (var (transform, children) in newChildren)
            {
                if (byId[transform]["m_Children"] is not { Kind: TypeTreeValueKind.Array } list)
                    continue;
                foreach (var child in children)
                {
                    _synthetic.Add(child);
                    list.Children.Add(new TypeTreeValue("data", "PPtr<Transform>", 1, TypeTreeValueKind.Class, null, new List<TypeTreeValue>
                    {
                        new("m_FileID", "int", 1, TypeTreeValueKind.Scalar, 0, null),
                        new("m_PathID", "SInt64", 1, TypeTreeValueKind.Scalar, child, null),
                    }));
                }
            }
            yaml = output.ToString();
            return replaced;
        }

        private TypeTreeValue? ReadTree(AnimeStudio.Object obj)
        {
            var tree = obj.serializedType?.m_Type;
            if (tree?.m_Nodes == null || tree.m_Nodes.Count == 0)
            {
                Result.Skipped++;
                return null;
            }
            try
            {
                return TypeTreeHelper.ReadTypedTree(tree, obj.reader);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
            {
                // Fields after the one that failed (for example a managed reference registry) are left at Unity's defaults.
                var partial = TypeTreeHelper.ReadTypedTreePartial(tree, obj.reader);
                Result.Partial++;
                if (Result.Problems.Count < 200)
                    Result.Problems.Add($"{obj.assetsFile.fileName} {obj.type} {obj.m_PathID}: written up to the field that failed ({e.Message})");
                return partial;
            }
        }

        private void WriteAsset(AnimeStudio.Object obj, string folder, HashSet<string> usedNames)
        {
            var kind = AssetKind.Of(obj);
            var guid = UnityProjectIds.AssetGuid(obj.assetsFile.fileName, obj.m_PathID);
            var name = obj is NamedObject named && !string.IsNullOrEmpty(named.m_Name) ? named.m_Name
                : obj is MonoBehaviour behaviour && !string.IsNullOrEmpty(behaviour.m_Name) ? behaviour.m_Name : obj.type.ToString();
            var typeFolder = obj.type.ToString();
            try
            {
                switch (obj)
                {
                    case Texture2D texture when obj.type == ClassIDType.Texture2D:
                        {
                            using var image = texture.ConvertToImage(true);
                            if (image == null)
                            {
                                Result.Skipped++;
                                return;
                            }
                            var path = UniquePath(folder, typeFolder, name, ".png", usedNames);
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            using (var stream = File.Create(path))
                                image.WriteToStream(stream, ImageFormat.Png);
                            WriteMeta(path, guid, TextureImporter(texture));
                            break;
                        }
                    case Mesh mesh:
                        {
                            var text = new StringWriter { NewLine = "\n" };
                            if (!UnityMeshYaml.Write(mesh, text))
                            {
                                Result.Skipped++;
                                return;
                            }
                            var path = UniquePath(folder, typeFolder, name, ".asset", usedNames);
                            WriteText(path, text.ToString());
                            WriteMeta(path, guid, NativeImporter(UnityMeshYaml.MainFileId));
                            break;
                        }
                    case AnimationClip clip:
                        {
                            var yaml = clip.Convert(Studio.assemblyLoader);
                            if (string.IsNullOrEmpty(yaml))
                            {
                                Result.Skipped++;
                                return;
                            }
                            var path = UniquePath(folder, typeFolder, name, ".anim", usedNames);
                            WriteText(path, yaml);
                            WriteMeta(path, guid, NativeImporter(kind.MainFileId));
                            break;
                        }
                    case AudioClip audio:
                        {
                            var data = audio.m_AudioData.GetData();
                            if (data == null || data.Length == 0)
                            {
                                Result.Skipped++;
                                return;
                            }
                            var converter = new AudioClipConverter(audio);
                            var wav = converter.IsSupport ? converter.ConvertToWav() : null;
                            var path = UniquePath(folder, typeFolder, name, wav != null ? ".wav" : converter.GetExtensionName(), usedNames);
                            WriteBytes(path, wav ?? data);
                            WriteMeta(path, guid, "AudioImporter:\n  externalObjects: {}\n  serializedVersion: 6\n  defaultSettings:\n    loadType: 0\n    sampleRateSetting: 0\n    sampleRateOverride: 44100\n    compressionFormat: 1\n    quality: 1\n    conversionMode: 0\n  forceToMono: 0\n  normalize: 1\n  preloadAudioData: 1\n  loadInBackground: 0\n  ambisonic: 0\n  3D: 1\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            break;
                        }
                    case Font font when font.m_FontData is { Length: > 4 }:
                        {
                            var otf = font.m_FontData[0] == 'O' && font.m_FontData[1] == 'T' && font.m_FontData[2] == 'T' && font.m_FontData[3] == 'O';
                            var path = UniquePath(folder, typeFolder, name, otf ? ".otf" : ".ttf", usedNames);
                            WriteBytes(path, font.m_FontData);
                            WriteMeta(path, guid, "TrueTypeFontImporter:\n  externalObjects: {}\n  serializedVersion: 4\n  fontSize: 16\n  forceTextureCase: -2\n  characterSpacing: 0\n  characterPadding: 1\n  includeFontData: 1\n  fontNames:\n  - " + UnityYamlWriter.Text(name) + "\n  fallbackFontReferences: []\n  customCharacters: \n  fontRenderingMode: 0\n  ascentCalculationMode: 1\n  useLegacyBoundsCalculation: 0\n  shouldRoundAdvanceValue: 1\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            break;
                        }
                    case TextAsset textAsset:
                        {
                            var path = UniquePath(folder, typeFolder, name, ".bytes", usedNames);
                            WriteBytes(path, textAsset.m_Script ?? Array.Empty<byte>());
                            WriteMeta(path, guid, "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            break;
                        }
                    case Shader shader:
                        {
                            var source = shader.Convert(null);
                            var path = UniquePath(folder, typeFolder, name, ".shader", usedNames);
                            WriteText(path, UnityShaderStub.Build(shader, source));
                            WriteText(Path.ChangeExtension(path, null) + ".decompiled.txt", source);
                            WriteMeta(Path.ChangeExtension(path, null) + ".decompiled.txt", UnityProjectIds.Guid("decompiled|" + guid), "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            WriteMeta(path, guid, "ShaderImporter:\n  externalObjects: {}\n  defaultTextures: []\n  nonModifiableTextures: []\n  preprocessorOverride: 0\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            break;
                        }
                    case VideoClip video when video.m_ExternalResources.m_Size > 0:
                        {
                            var extension = Path.GetExtension(video.m_OriginalPath);
                            var path = UniquePath(folder, typeFolder, name, string.IsNullOrEmpty(extension) ? ".mp4" : extension, usedNames);
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            video.m_VideoData.WriteData(path);
                            WriteMeta(path, guid, "VideoClipImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  useLegacyImporter: 0\n  quality: 0.5\n  isColorLinear: 0\n  frameRange: 0\n  startFrame: -1\n  endFrame: -1\n  colorSpace: 0\n  deinterlace: 0\n  encodeAlpha: 0\n  flipVertical: 0\n  flipHorizontal: 0\n  importAudio: 1\n  targetSettings: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
                            break;
                        }
                    default:
                        {
                            var tree = ReadTree(obj);
                            if (tree == null)
                                return;
                            var path = UniquePath(folder, typeFolder, name, kind.Extension, usedNames);
                            var key = $"asset:{obj.assetsFile.fileName}:{obj.m_PathID}";
                            var text = new StringWriter { NewLine = "\n" };
                            text.Write(UnityYamlWriter.Header);
                            new UnityYamlWriter(text, pptr => Resolve(pptr, obj.assetsFile, key)).WriteDocument((int)obj.type, kind.MainFileId, tree);
                            WriteText(path, text.ToString());
                            WriteMeta(path, guid, NativeImporter(kind.MainFileId));
                            break;
                        }
                }
                Result.Files++;
                Result.Objects++;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or IndexOutOfRangeException)
            {
                Result.Skipped++;
                if (Result.Problems.Count < 200)
                    Result.Problems.Add($"{obj.assetsFile.fileName} {obj.type} {obj.m_PathID} ({name}): {e.Message}");
            }
        }

        private static string NativeImporter(long mainFileId) =>
            $"NativeFormatImporter:\n  externalObjects: {{}}\n  mainObjectFileID: {mainFileId}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n";

        private static string TextureImporter(Texture2D texture)
        {
            var settings = texture.m_TextureSettings;
            var builder = new StringBuilder();
            builder.Append("TextureImporter:\n  internalIDToNameTable: []\n  externalObjects: {}\n  serializedVersion: 11\n");
            builder.Append("  mipmaps:\n    mipMapMode: 0\n    enableMipMap: ").Append(texture.m_MipCount > 1 ? 1 : 0).Append('\n');
            builder.Append("    sRGBTexture: ").Append(texture.m_ColorSpace == 0 ? 0 : 1).Append('\n');
            builder.Append("  isReadable: 0\n  textureSettings:\n    serializedVersion: 2\n");
            if (settings != null)
            {
                builder.Append("    filterMode: ").Append(settings.m_FilterMode).Append('\n');
                builder.Append("    aniso: ").Append(settings.m_Aniso).Append('\n');
                builder.Append("    mipBias: ").Append(UnityYamlWriter.FloatText(settings.m_MipBias)).Append('\n');
                builder.Append("    wrapU: ").Append(settings.m_WrapMode).Append('\n');
                builder.Append("    wrapV: ").Append(settings.m_WrapV).Append('\n');
                builder.Append("    wrapW: ").Append(settings.m_WrapW).Append('\n');
            }
            builder.Append("  maxTextureSize: 8192\n  alphaUsage: 1\n  alphaIsTransparency: 0\n  textureType: 0\n  textureShape: 1\n");
            builder.Append("  platformSettings:\n  - serializedVersion: 3\n    buildTarget: DefaultTexturePlatform\n    maxTextureSize: 8192\n    textureCompression: 1\n");
            builder.Append("  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            return builder.ToString();
        }

        private string UniquePath(string folder, string typeFolder, string name, string extension, HashSet<string> used)
        {
            var baseName = SafeName(name);
            var relative = Path.Combine(typeFolder, baseName + extension);
            for (var i = 1; !used.Add(relative); i++)
                relative = Path.Combine(typeFolder, $"{baseName}_{i}{extension}");
            return Path.Combine(folder, relative);
        }

        internal static string SafeName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (var c in name.Trim())
                builder.Append(invalid.Contains(c) || c is '/' or '\\' ? '_' : c);
            var result = builder.ToString().Trim('.', ' ');
            if (result.Length == 0)
                result = "_";
            return result.Length > 120 ? result[..120] : result;
        }

        private static void WriteText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static void WriteBytes(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }

        internal static void WriteMeta(string assetPath, string guid, string importer) =>
            WriteText(assetPath + ".meta", $"fileFormatVersion: 2\nguid: {guid}\n{importer}");
    }

    /// <summary>How an asset class is stored in the project: file extension, main object fileID and whether an importer creates it.</summary>
    internal readonly record struct AssetKind(string Extension, long MainFileId, bool Imported)
    {
        public static AssetKind Of(AnimeStudio.Object obj) => obj.type switch
        {
            ClassIDType.Texture2D => new(".png", 2800000, true),
            ClassIDType.Mesh => new(".asset", 4300000, false),
            ClassIDType.AnimationClip => new(".anim", 7400000, false),
            ClassIDType.AudioClip => new(".wav", 8300000, true),
            ClassIDType.Font => new(".ttf", 12800000, true),
            ClassIDType.TextAsset => new(".bytes", 4900000, true),
            ClassIDType.Shader => new(".shader", 4800000, true),
            ClassIDType.VideoClip => new(".mp4", 32900000, true),
            ClassIDType.Material => new(".mat", 2100000, false),
            ClassIDType.AnimatorController => new(".controller", 9100000, false),
            ClassIDType.AnimatorOverrideController => new(".overrideController", 22100000, false),
            ClassIDType.AvatarMask => new(".mask", 31900000, false),
            ClassIDType.PhysicMaterial => new(".physicMaterial", 13400000, false),
            ClassIDType.RenderTexture => new(".renderTexture", 8400000, false),
            ClassIDType.Cubemap => new(".cubemap", 8900000, false),
            ClassIDType.MonoBehaviour => new(".asset", 11400000, false),
            _ => new(".asset", (long)(int)obj.type * 100000, false),
        };
    }
}
