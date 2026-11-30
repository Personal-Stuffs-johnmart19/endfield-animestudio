using AnimeStudio;

// Manual probe, not part of the default run (it needs local game data):
//   AnimeStudio.CLI.Tests fbx-export <chunk-or-folder> <animator-name> <clip-name> <out.fbx>
// Loads the input with --game ArknightsEndfield, binds the named AnimationClip to the named
// Animator and writes an FBX through AnimeStudio.FBXNative, so the native exporter and the
// Endfield ACL clip decoder can be checked end to end (for example by re-reading the file with
// the FBX SDK).
static class FbxExportProbe
{
    public static int Run(string input, string animatorName, string clipName, string output)
    {
        var files = Directory.Exists(input) ? Directory.GetFiles(input, "*.chk") : [input];
        var manager = new AssetsManager { Game = GameManager.GetGame(GameType.ArknightsEndfield), ResolveDependencies = false };
        manager.LoadFiles(files);
        var objects = manager.assetsFileList.SelectMany(file => file.Objects).ToList();
        var animator = objects.OfType<Animator>().FirstOrDefault(a => a.m_GameObject.TryGet(out var go) && go.m_Name == animatorName);
        var clip = objects.OfType<AnimationClip>().FirstOrDefault(c => c.m_Name == clipName);
        if (animator == null || clip == null)
        {
            Console.Error.WriteLine($"animator found: {animator != null}, clip found: {clip != null}");
            return 1;
        }

        var options = new ModelConverter.Options
        {
            imageFormat = ImageFormat.Png,
            game = manager.Game,
            collectAnimations = false,
            exportMaterials = false,
            convertTextures = false,
            materials = [],
            // Same defaults as AnimeStudio.CLI's App.config: UV0 and UV1 exported as channels 0 and 1.
            uvs = new Dictionary<string, (bool, int)> { ["UV0"] = (true, 0), ["UV1"] = (true, 1), ["UV2"] = (false, 0), ["UV3"] = (false, 0), ["UV4"] = (false, 0), ["UV5"] = (false, 0), ["UV6"] = (false, 0), ["UV7"] = (false, 0) },
            texs = [],
        };
        var converter = new ModelConverter(animator, options, [clip]);
        ModelExporter.ExportFbx(output, converter, new Fbx.ExportOptions
        {
            eulerFilter = true,
            filterPrecision = 0.25f,
            exportAllNodes = true,
            exportSkins = true,
            exportAnimations = true,
            exportBlendShape = true,
            castToBone = false,
            boneSize = 10,
            scaleFactor = 1,
            fbxVersion = 3,
            fbxFormat = 0,
        });
        Console.WriteLine($"meshes={converter.MeshList.Count} animations={converter.AnimationList.Count} -> {output}");
        return File.Exists(output) ? 0 : 1;
    }
}
