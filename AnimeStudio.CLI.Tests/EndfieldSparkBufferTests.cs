using System;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.CLI;
using AnimeStudio.Endfield;

internal static class EndfieldSparkBufferTests
{
    public static void Run()
    {
        TestMinimalRootMap();
        TestLongMapValues();
        TestTrailingBytesRejected();
        TestInvalidPointerRejected();
        TestNegativeAndOverflowCountsRejected();
        TestUnsupportedRootAndArrayKindsRejected();
        TestUnterminatedStringRejected();
        TestInvalidUtf8Rejected();
        TestDeclaredSchema();
    }

    /// <summary>The declared schema (root, beans, fields) and the corpus-style field paths of a table.</summary>
    private static void TestDeclaredSchema()
    {
        var fixture = BuildRootMapFixture();
        var schema = EndfieldSparkBuffer.ReadSchema(fixture);
        var root = schema["root"]!;
        if ((string?)root["type"] != "map" || (string?)root["key"] != "string" || (string?)root["value"] != "B" || (string?)root["name"] != "Root")
            throw new InvalidOperationException("SparkBuffer root definition read incorrectly: " + root);
        var bean = schema["beans"]![0]!;
        if ((string?)bean["name"] != "B" || (string?)bean["hash"] != "0x0000007B" || (string?)bean["fields"]![0]!["type"] != "int")
            throw new InvalidOperationException("SparkBuffer bean definition read incorrectly: " + bean);
        var table = EndfieldTableSchemas.Read("Table/Root.bytes", fixture);
        if (table.Name != "Root" || table.Rows != 1 || table.Error != null)
            throw new InvalidOperationException($"Table read incorrectly: {table.Name} {table.Rows} {table.Error}");

        // Nested beans, arrays and maps: a row's fields, name[] for elements, name{} for map values, to depth 3.
        var nested = Newtonsoft.Json.Linq.JObject.Parse("""
            {"root": {"type": "map", "key": "string", "value": "Row"},
             "beans": [
               {"name": "Row", "fields": [{"name": "id", "type": "string"}, {"name": "levels", "type": "map<int,Level>"}, {"name": "tags", "type": "array<string>"}]},
               {"name": "Level", "fields": [{"name": "cost", "type": "array<Cost>"}]},
               {"name": "Cost", "fields": [{"name": "count", "type": "long"}]}]}
            """);
        var paths = string.Join(";", EndfieldTableSchemas.FieldPaths(nested).Select(p => p.Path + "=" + p.Type));
        const string Expected = "id=string;levels=map<int,Level>;levels{}=Level;levels{}.cost=array<Cost>;tags=array<string>;tags[]=string";
        if (paths != Expected)
            throw new InvalidOperationException($"Field paths: expected {Expected}, got {paths}");
    }

    private static void TestMinimalRootMap()
    {
        var result = EndfieldSparkBuffer.ParseBytes(BuildRootMapFixture());
        if (result.Name != "Root" || result.Data["a"]?["x"]?.ToObject<int>() != 42)
        {
            throw new InvalidOperationException("SparkBuffer minimal root map fixture decoded incorrectly");
        }
    }

    private static void TestLongMapValues()
    {
        var payload = BuildLongMapFixture();
        var result = EndfieldSparkBuffer.ParseBytes(payload);
        if (result.Data["-7"]?.ToObject<long>() != long.MinValue ||
            result.Data["2"]?.ToObject<long>() != long.MaxValue)
            throw new InvalidOperationException("SparkBuffer Long map values lost signed 64-bit precision");
        Array.Resize(ref payload, payload.Length - 1);
        AssertThrows("Int64", () => EndfieldSparkBuffer.ParseBytes(payload));
        payload = BuildLongMapFixture();
        Array.Resize(ref payload, payload.Length + 1);
        payload[^1] = 0xA5;
        AssertThrows("trailing bytes", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static byte[] BuildLongMapFixture()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(12); // definition offset
        writer.Write(16); // root offset
        writer.Write(24); // data offset
        writer.Write(0); // no bean definitions
        writer.Write((byte)10); // root Map
        WriteCString(writer, "Root");
        writer.Write((byte)2); // Int keys
        writer.Write((byte)3); // Long values
        writer.Write(2);
        writer.Write(0L); writer.Write(0L); // pointer table
        writer.Write(-7);
        while ((stream.Position & 7) != 0) writer.Write((byte)0);
        writer.Write(long.MinValue);
        writer.Write(2);
        while ((stream.Position & 7) != 0) writer.Write((byte)0);
        writer.Write(long.MaxValue);
        return stream.ToArray();
    }

    private static void TestTrailingBytesRejected()
    {
        var payload = BuildRootMapFixture();
        Array.Resize(ref payload, payload.Length + 1);
        payload[^1] = 0xA5;
        AssertThrows("trailing bytes", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void TestInvalidPointerRejected()
    {
        var payload = BuildRootMapFixture();
        // The root-map bean pointer is dataOffset + 16. Point it beyond EOF.
        var dataOffset = BitConverter.ToInt32(payload, 8);
        BitConverter.GetBytes(payload.Length + 100).CopyTo(payload, dataOffset + 16);
        AssertThrows("bean pointer", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void TestNegativeAndOverflowCountsRejected()
    {
        var payload = BuildRootMapFixture();
        var dataOffset = BitConverter.ToInt32(payload, 8);
        BitConverter.GetBytes(-1).CopyTo(payload, dataOffset);
        AssertThrows("root map item count", () => EndfieldSparkBuffer.ParseBytes(payload));

        payload = BuildRootMapFixture();
        BitConverter.GetBytes(int.MaxValue).CopyTo(payload, BitConverter.ToInt32(payload, 0));
        AssertThrows("type definition count", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void TestUnsupportedRootAndArrayKindsRejected()
    {
        var payload = BuildRootMapFixture();
        var rootOffset = BitConverter.ToInt32(payload, 4);
        payload[rootOffset] = 1; // Byte root kind.
        AssertThrows("unsupported root type", () => EndfieldSparkBuffer.ParseBytes(payload));

        payload = BuildRootMapFixture(includeArrayByteField: true);
        AssertThrows("unsupported field type", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void TestUnterminatedStringRejected()
    {
        var payload = BuildRootMapFixture();
        var rootOffset = BitConverter.ToInt32(payload, 4);
        // Remove the root name terminator by replacing it with a nonzero byte.
        for (var i = rootOffset + 5; i < payload.Length; i++)
        {
            payload[i] = 0x7F;
        }
        AssertThrows("truncated null-terminated string", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void TestInvalidUtf8Rejected()
    {
        var payload = BuildRootMapFixture();
        var rootOffset = BitConverter.ToInt32(payload, 4);
        payload[rootOffset + 1] = 0xFF;
        AssertThrows("invalid UTF-8", () => EndfieldSparkBuffer.ParseBytes(payload));
    }

    private static void AssertThrows(string expected, Action action)
    {
        try
        {
            action();
        }
        catch (EndfieldSparkBufferException exception)
        {
            if (!exception.Message.Contains(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"SparkBuffer negative fixture expected '{expected}', got '{exception.Message}'");
            }
            return;
        }
        throw new InvalidOperationException($"SparkBuffer negative fixture did not fail: {expected}");
    }

    private static byte[] BuildRootMapFixture(bool includeArrayByteField = false)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        var typeOffset = checked((int)stream.Position);
        writer.Write(1); // one bean definition
        writer.Write((byte)8); // Bean
        Align4(writer);
        writer.Write(123);
        WriteCString(writer, "B");
        Align4(writer);
        writer.Write(includeArrayByteField ? 2 : 1);
        WriteCString(writer, "x");
        writer.Write((byte)2); // Int
        if (includeArrayByteField)
        {
            WriteCString(writer, "bad");
            writer.Write((byte)9); // Array
            writer.Write((byte)1); // Byte item kind, rejected by the reader
        }

        var rootOffset = checked((int)stream.Position);
        writer.Write((byte)10); // Map
        WriteCString(writer, "Root");
        writer.Write((byte)7); // String key
        writer.Write((byte)8); // Bean value
        Align4(writer);
        writer.Write(123);

        var dataOffset = checked((int)stream.Position);
        writer.Write(1); // one map item
        writer.Write(0L); // reserved pointer table prefix
        var keyOffsetPosition = checked((int)stream.Position);
        writer.Write(0); // key string offset
        var beanOffsetPosition = checked((int)stream.Position);
        writer.Write(0); // bean pointer
        var keyOffset = checked((int)stream.Position);
        WriteCString(writer, "a");
        var beanOffset = checked((int)stream.Position);
        writer.Write(42);
        var arrayOffsetPosition = -1;
        if (includeArrayByteField)
        {
            arrayOffsetPosition = checked((int)stream.Position);
            writer.Write(0); // array data pointer
            writer.Write(1); // one Byte item
            writer.Write((byte)1);
        }

        var payload = stream.ToArray();
        BitConverter.GetBytes(typeOffset).CopyTo(payload, 0);
        BitConverter.GetBytes(rootOffset).CopyTo(payload, 4);
        BitConverter.GetBytes(dataOffset).CopyTo(payload, 8);
        BitConverter.GetBytes(keyOffset).CopyTo(payload, keyOffsetPosition);
        BitConverter.GetBytes(beanOffset).CopyTo(payload, beanOffsetPosition);
        if (arrayOffsetPosition >= 0)
        {
            var arrayOffset = arrayOffsetPosition + sizeof(int);
            BitConverter.GetBytes(arrayOffset).CopyTo(payload, arrayOffsetPosition);
        }
        return payload;
    }

    private static void WriteCString(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.UTF8.GetBytes(value));
        writer.Write((byte)0);
    }

    private static void Align4(BinaryWriter writer)
    {
        while ((writer.BaseStream.Position & 3) != 0)
        {
            writer.Write((byte)0);
        }
    }
}
