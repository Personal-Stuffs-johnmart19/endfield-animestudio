using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.CLI;
using AnimeStudio.Endfield;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>Synthetic FlatBuffers built by hand against a schema recovered from a synthetic IL2CPP map.</summary>
internal static class EndfieldFlatBufferTests
{
    public static void Run()
    {
        var schema = LoadSchema();
        var vec3 = schema.Types["T.Vec3"];
        if (!vec3.IsStruct || vec3.Size != 12 || vec3.Fields[2].Offset != 8)
            throw new InvalidDataException("Struct layout was not recovered from the getters.");
        if (schema.Types["T.Root"].Fields.Select(f => f.Name).SequenceEqual(new[] { "Id", "Name", "Items", "Pos", "Values" }) is false)
            throw new InvalidDataException("Table fields are not in getter order or include *Length helpers.");
        if (schema.Roots.Select(r => r.Name).SequenceEqual(new[] { "T.Root" }) is false)
            throw new InvalidDataException("Only types with GetRootAs are roots.");

        var decoder = new EndfieldFlatBufferDecoder(schema);
        var buffer = BuildBuffer();
        var plain = decoder.Decode(buffer) ?? throw new InvalidDataException("The plain buffer did not decode.");
        Check(plain, compressed: false);
        var compressed = decoder.Decode(Compress(buffer)) ?? throw new InvalidDataException("The LZ4Inv buffer did not decode.");
        Check(compressed, compressed: true);

        var unterminated = BuildBuffer();
        unterminated[61] = (byte)'!';
        if (decoder.Decode(unterminated) != null)
            throw new InvalidDataException("A string without its terminator was accepted.");
        var shortVector = BuildBuffer();
        BinaryPrimitives.WriteUInt32LittleEndian(shortVector.AsSpan(88), 1000);
        if (decoder.Decode(shortVector) != null)
            throw new InvalidDataException("A vector running past the buffer was accepted.");
        var extraSlot = BuildBuffer();
        BinaryPrimitives.WriteUInt16LittleEndian(extraSlot.AsSpan(4), 16); // six slots; the schema has five fields
        if (decoder.Decode(extraSlot) != null)
            throw new InvalidDataException("A vtable with more slots than the schema was accepted.");

        var inferred = EndfieldFlatBufferStructure.Infer(Compress(unterminated)) ?? throw new InvalidDataException("No structure for a valid table.");
        if (inferred.Json["root"]?["$slots"]?.Value<int>() != 5 || inferred.Json["compressed"]?.Value<bool>() != true ||
            inferred.Json["root"]?["f2"]?["tables"]?[0]?["f0"]?["int32"]?.Value<int>() != 7)
            throw new InvalidDataException("The inferred structure lost the vtable layout or the nested table.");
        // A scalar vector is bounded by the next object (here the buffer end), which gives its element width.
        var values = inferred.Json["root"]?["f4"];
        if (values?["elementWidth"]?.Value<int>() != 4 || values["int32"]?.Select(v => v.Value<int>()).SequenceEqual(new[] { -1, 3 }) != true)
            throw new InvalidDataException($"The int32 vector was not typed from its bounds: {values}");
        if (EndfieldFlatBufferStructure.Infer(Encoding.ASCII.GetBytes("not a flatbuffer at all")) != null)
            throw new InvalidDataException("Text was taken for a FlatBuffer.");
        TestFactoryGridRoot();
        TestTerrainTexture();
        Console.WriteLine("FlatBuffers and terrain fixtures passed");
    }

    private static void TestFactoryGridRoot()
    {
        const string factory = "Beyond.Gameplay.Factory.FBFactoryChunkData";
        const string dynamic = "Beyond.Gameplay.Core.DynamicScene.FBDynamicSceneSingleGrid";
        var schema = LoadSchema();
        var existing = schema.Types["T.Root"];
        existing.IsRoot = false;
        foreach (var root in new[] { factory, dynamic })
        {
            schema.Types.Add(root, new EndfieldFlatBufferSchema.TypeDef
            {
                Name = root,
                IsRoot = true,
                Fields = existing.Fields,
            });
        }

        var decoder = new EndfieldFlatBufferDecoder(schema);
        var bytes = BuildBuffer();
        AssertThrows(() => decoder.Decode(bytes, "unidentified.bytes"), "ambiguous data without a filename hint");
        const string fileName = "fbgrids_-2_-1.bytes";
        if (decoder.Decode(bytes, fileName)?.RootType != factory ||
            decoder.Decode(bytes, "FBGRIDS_0_0.bytes")?.RootType != factory)
            throw new InvalidDataException("A factory grid did not select its native root.");
        if (decoder.Decode(bytes[..16], fileName) != null)
            throw new InvalidDataException("The factory grid filename accepted a truncated buffer.");
        bytes[61] = (byte)'!';
        if (decoder.Decode(bytes, fileName) != null)
            throw new InvalidDataException("The factory grid filename accepted a malformed field.");
    }

    /// <summary>A 2x2 R8G8 height tile (uint16 heights 0x0102, 0x0304, 0x0506, 0x0708) behind LZ4Inv.</summary>
    private static void TestTerrainTexture()
    {
        var tret = new byte[EndfieldTerrainTexture.HeaderLength + 8];
        "TRET"u8.CopyTo(tret);
        BinaryPrimitives.WriteInt32LittleEndian(tret.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tret.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(tret.AsSpan(10), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(tret.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tret.AsSpan(14), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(tret.AsSpan(16), 8);
        new byte[] { 2, 1, 4, 3, 6, 5, 8, 7 }.CopyTo(tret, EndfieldTerrainTexture.HeaderLength);
        var texture = EndfieldTerrainTexture.Read(Compress(tret)) ?? throw new InvalidDataException("The TRET tile was not read.");
        if (!texture.Compressed || texture.Width != 2 || texture.FormatName != "R8G8_UNorm")
            throw new InvalidDataException("TRET header fields were misread.");
        var png = EndfieldTerrainTexture.ToPng(texture, EndfieldTerrainTexture.IsHeightMap("Terrain_0_0_0_H.bytes")) ?? throw new InvalidDataException("No heightmap PNG.");
        if (png[24] != 16 || png[25] != 0)
            throw new InvalidDataException("The heightmap is not a 16-bit grayscale PNG.");
        using var image = SkiaSharp.SKBitmap.Decode(png) ?? throw new InvalidDataException("The heightmap PNG does not decode.");
        if (image.Width != 2 || image.Height != 2)
            throw new InvalidDataException("The heightmap PNG has the wrong size.");
        var wrong = (byte[])tret.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(wrong.AsSpan(16), 9);
        AssertThrows(() => EndfieldTerrainTexture.Read(wrong), "a TRET length that disagrees with the data");
        if (EndfieldTerrainTexture.Read(Encoding.ASCII.GetBytes("plain text, not a texture")) != null)
            throw new InvalidDataException("Text was taken for a TRET texture.");

        // Android terrain: GraphicsFormat 130 (RGBA_ASTC4X4_UNorm), 8x8, one mip of four void-extent (solid colour) blocks.
        var block = new byte[] { 0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0xFF, 0xFF };
        var astc = new byte[EndfieldTerrainTexture.HeaderLength + 64];
        "TRET"u8.CopyTo(astc);
        BinaryPrimitives.WriteInt32LittleEndian(astc.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(astc.AsSpan(8), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(astc.AsSpan(10), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(astc.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(astc.AsSpan(14), 130);
        BinaryPrimitives.WriteUInt32LittleEndian(astc.AsSpan(16), 64);
        for (var i = 0; i < 4; i++)
            block.CopyTo(astc, EndfieldTerrainTexture.HeaderLength + i * 16);
        var astcTexture = EndfieldTerrainTexture.Read(astc) ?? throw new InvalidDataException("The ASTC TRET tile was not read.");
        if (astcTexture.FormatName != "RGBA_ASTC4X4_UNorm")
            throw new InvalidDataException("GraphicsFormat 130 is not ASTC 4x4: " + astcTexture.FormatName);
        using var red = SkiaSharp.SKBitmap.Decode(EndfieldTerrainTexture.ToPng(astcTexture) ?? throw new InvalidDataException("No ASTC PNG."));
        var pixel = red.GetPixel(3, 3);
        if (red.Width != 8 || pixel.Red != 255 || pixel.Green != 0 || pixel.Blue != 0 || pixel.Alpha != 255)
            throw new InvalidDataException($"The ASTC tile decoded to {pixel} instead of opaque red.");
    }

    private static void AssertThrows(Action action, string what)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidDataException($"Expected rejection of {what}.");
    }

    private static void Check(EndfieldFlatBufferDecoder.Result result, bool compressed)
    {
        var json = result.Json;
        if (result.RootType != "T.Root" || result.Compressed != compressed || (string?)json["$type"] != "T.Root" ||
            json["Id"]?.Value<uint>() != 0xDEADBEEF || (string?)json["Name"] != "hello" ||
            json["Items"]?[0]?["Count"]?.Value<short>() != 7 || json["Pos"]?["Z"]?.Value<float>() != 3f ||
            !json["Values"]!.Select(v => v.Value<int>()).SequenceEqual(new[] { -1, 3 }))
            throw new InvalidDataException($"Decoded buffer differs: {json}");
    }

    private static EndfieldFlatBufferSchema LoadSchema()
    {
        static JObject Type(string name, string kind, params (string Name, string Signature, bool Static)[] methods) => new()
        {
            ["fullName"] = name,
            ["fields"] = new JArray(new JObject { ["name"] = "__p", ["type"] = "Google.FlatBuffers." + kind }),
            ["methods"] = new JArray(methods.Select(m => new JObject { ["name"] = m.Name, ["signature"] = m.Signature, ["static"] = m.Static })),
        };
        var map = new JObject
        {
            ["format"] = "test",
            ["types"] = new JArray(
                new JObject { ["fullName"] = "T.NotFlatBuffers", ["fields"] = new JArray(), ["methods"] = new JArray() },
                Type("T.Root", "Table",
                    ("GetRootAsRoot", "T.Root T.Root::GetRootAsRoot(Google.FlatBuffers.ByteBuffer _bb)", true),
                    ("get_ByteBuffer", "Google.FlatBuffers.ByteBuffer T.Root::get_ByteBuffer()", false),
                    ("get_Id", "System.UInt32 T.Root::get_Id()", false),
                    ("get_Name", "System.String T.Root::get_Name()", false),
                    ("Items", "T.Item T.Root::Items(System.Int32 j)", false),
                    ("get_ItemsLength", "System.Int32 T.Root::get_ItemsLength()", false),
                    ("get_Pos", "T.Vec3 T.Root::get_Pos()", false),
                    ("Values", "System.Int32 T.Root::Values(System.Int32 j)", false),
                    ("get_ValuesLength", "System.Int32 T.Root::get_ValuesLength()", false)),
                Type("T.Item", "Table", ("get_Count", "System.Int16 T.Item::get_Count()", false)),
                Type("T.Vec3", "Struct",
                    ("get_X", "System.Single T.Vec3::get_X()", false),
                    ("get_Y", "System.Single T.Vec3::get_Y()", false),
                    ("get_Z", "System.Single T.Vec3::get_Z()", false))),
        };
        var directory = Directory.CreateTempSubdirectory("animestudio-fb-map-");
        try
        {
            var path = Path.Combine(directory.FullName, "il2cpp-map.json");
            File.WriteAllText(path, map.ToString());
            var schema = EndfieldFlatBuffersCli.LoadSchema(path);
            var headerPath = Path.Combine(directory.FullName, EndfieldFlatBufferSchema.SplitMapHeaderFile);
            var typesPath = directory.CreateSubdirectory("types").FullName;
            const string first = "Example.part000.jsonl";
            const string second = "Example.part001.jsonl";
            const string other = "Other.part000.jsonl";
            var rows = (JArray)map["types"]!;
            File.WriteAllText(headerPath, new JObject
            {
                ["format"] = 1,
                ["typeCount"] = rows.Count,
                ["assemblies"] = new JObject
                {
                    ["Example.dll"] = new JObject { ["types"] = 3, ["parts"] = new JArray(first, second) },
                    ["Other.dll"] = new JObject { ["types"] = 1, ["parts"] = new JArray(other) },
                },
            }.ToString());
            File.WriteAllLines(Path.Combine(typesPath, first), [rows[0].ToString(Formatting.None), rows[1].ToString(Formatting.None)]);
            var secondPath = Path.Combine(typesPath, second);
            File.WriteAllLines(secondPath, [rows[2].ToString(Formatting.None)]);
            File.WriteAllLines(Path.Combine(typesPath, other), [rows[3].ToString(Formatting.None)]);
            File.WriteAllText(Path.Combine(typesPath, "Stale.part000.jsonl"), "unlisted");
            foreach (var splitPath in new[] { directory.FullName, headerPath })
            {
                var split = EndfieldFlatBuffersCli.LoadSchema(splitPath);
                if (!JToken.DeepEquals(JObject.FromObject(schema), JObject.FromObject(split)))
                    throw new InvalidDataException("The split IL2CPP map recovered different FlatBuffers schemas.");
            }
            File.WriteAllText(secondPath, "");
            AssertThrows(() => EndfieldFlatBuffersCli.LoadSchema(headerPath), "a truncated IL2CPP type shard");
            return schema;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Root { Id = 0xDEADBEEF, Name = "hello", Items = [{ Count = 7 }], Pos = (1, 2, 3), Values = [-1, 3] }.</summary>
    private static byte[] BuildBuffer()
    {
        var b = new byte[100];
        void U16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), (ushort)value);
        void I32(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), value);
        I32(0, 20);                                                     // root table
        U16(4, 14); U16(6, 32); U16(8, 4); U16(10, 8); U16(12, 12); U16(14, 16); U16(16, 28);
        I32(20, 20 - 4);                                                // root -> vtable
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(24), 0xDEADBEEF);
        I32(28, 52 - 28);                                               // Name
        I32(32, 64 - 32);                                               // Items
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(36), 1f);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(40), 2f);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(44), 3f);
        I32(48, 88 - 48);                                               // Values
        I32(52, 5); Encoding.ASCII.GetBytes("hello").CopyTo(b, 56);     // string, terminator at 61
        I32(64, 1); I32(68, 80 - 68);                                   // Items vector
        U16(72, 6); U16(74, 8); U16(76, 4);                             // Item vtable
        I32(80, 80 - 72); U16(84, 7);                                   // Item table
        I32(88, 2); I32(92, -1); I32(96, 3);                            // Values vector
        return b;
    }

    /// <summary>An LZ4Inv stream of one literal run behind the little-endian uncompressed size.</summary>
    private static byte[] Compress(byte[] data)
    {
        var output = new MemoryStream();
        output.Write(BitConverter.GetBytes(data.Length));
        output.WriteByte(0x33); // LZ4Inv token: literal length 15, match length 0
        var rest = data.Length - 15;
        for (; rest >= 255; rest -= 255)
            output.WriteByte(255);
        output.WriteByte((byte)rest);
        output.Write(data);
        return output.ToArray();
    }
}
