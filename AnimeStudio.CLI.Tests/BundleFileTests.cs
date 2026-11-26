using System.Buffers.Binary;
using System.Text;
using AnimeStudio;

internal static class BundleFileTests
{
    public static void Run()
    {
        TestEmbeddedBundle(6);
        TestEmbeddedBundle(7);
    }

    private static void TestEmbeddedBundle(int version)
    {
        byte[] payload = { 7, 12, 55, 99 };
        var bundleBytes = CreateBundle(payload, version);

        using var source = new MemoryStream();
        source.Write(bundleBytes);
        while (source.Position % 16 != 1)
        {
            source.WriteByte(0);
        }
        var secondBundleStart = source.Position;
        source.Write(bundleBytes);
        source.Write(new byte[16]);
        source.Position = 0;

        using var reader = new FileReader("synthetic.bundle", source);
        reader.Position = secondBundleStart;
        var bundle = new BundleFile(reader, new Game(GameType.Normal, "test"));
        var file = bundle.fileList.Single();
        using var member = file.stream;
        using var actual = new MemoryStream();
        member.CopyTo(actual);
        if (file.path != "CAB-fixture" || member.CanWrite || !actual.ToArray().SequenceEqual(payload))
        {
            throw new InvalidOperationException("Embedded bundle should expose its own trailer and a readable, read-only member.");
        }
    }

    private static byte[] CreateBundle(byte[] payload, int version)
    {
        using var directory = new MemoryStream();
        using var entries = new BinaryWriter(directory);
        entries.Write(new byte[16]);
        WriteInt32(entries, 1);
        WriteInt32(entries, payload.Length);
        WriteInt32(entries, payload.Length);
        entries.Write((short)0);
        WriteInt32(entries, 1);
        entries.Write(0L);
        entries.Write(BinaryPrimitives.ReverseEndianness((long)payload.Length));
        WriteInt32(entries, 0);
        entries.Write("CAB-fixture\0"u8);

        using var bundle = new MemoryStream();
        using var writer = new BinaryWriter(bundle, Encoding.UTF8);
        writer.Write("UnityFS\0"u8);
        WriteInt32(writer, version);
        writer.Write("5.x.x\0"u8);
        writer.Write("2019.4.0f1\0"u8);
        var sizePosition = bundle.Position;
        writer.Write(0L);
        WriteInt32(writer, (int)directory.Length);
        WriteInt32(writer, (int)directory.Length);
        WriteInt32(writer, (int)(ArchiveFlags.BlocksAndDirectoryInfoCombined | ArchiveFlags.BlocksInfoAtTheEnd));
        if (version >= 7)
        {
            while (bundle.Position % 16 != 0)
            {
                writer.Write((byte)0);
            }
        }
        writer.Write(payload);
        writer.Write(directory.ToArray());
        var size = bundle.Length;
        bundle.Position = sizePosition;
        writer.Write(BinaryPrimitives.ReverseEndianness(size));
        return bundle.ToArray();
    }

    private static void WriteInt32(BinaryWriter writer, int value) =>
        writer.Write(BinaryPrimitives.ReverseEndianness(value));
}
