using System;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Endfield;

/// <summary>Synthetic irradiance volume indexes, volumes and region files built by hand.</summary>
internal static class EndfieldIrradianceVolumeTests
{
    public static void Run()
    {
        // Revision 3: one state, two variants, two volume files of 2 + 1 bricks, one root record per root.
        var v3 = Index(3, w =>
        {
            Bricks(w, 3, new (uint Offset, uint Size)[] { (0, 10), (10, 6), (0, 8) });
            w.Write(2u);
            for (var i = 0; i < 2; i++)
                foreach (var value in new uint[] { 1, 0, 2, 3, 0 })
                    w.Write(value);
        });
        var index = EndfieldIrradianceVolume.ParseIndex(v3);
        Expect(index.Layout == "v3" && index.Revision == 3 && index.States.Single() == "under_construction", "v3 states are read");
        Expect(index.Variants[1].Hash == 0x487379AA && index.Variants[1].States.SequenceEqual(new[] { 0 }), "variants keep their state indices");
        Expect(index.Files.SequenceEqual(new[] { "iv_0_0.bytes", "iv_1215527338_0.bytes" }) && index.GridCells.Length == 8, "files and the B³ grid are read");
        Expect(index.Bricks.Count == 3 && index.Bricks[1].Offset == 10 && index.RootRecords.Count == 2, "bricks and root records are read");
        var groups = EndfieldIrradianceVolume.Placement(index, new long[] { 16, 8 });
        Expect(groups[0].Count == 2 && groups[1].Count == 1, "bricks are placed in their volume files");
        Expect(Throws(() => EndfieldIrradianceVolume.Placement(index, new long[] { 17, 8 })), "a volume the bricks do not cover is rejected");
        Expect(Throws(() => EndfieldIrradianceVolume.ParseIndex(v3.Append((byte)0).ToArray())), "trailing bytes are rejected");
        var stored = new byte[] { 1, 2, 3, 4, 5, 6 };
        Expect(EndfieldIrradianceVolume.Inflate(stored, index.Bricks[1]).SequenceEqual(stored), "an uncompressed brick is its stored bytes");

        // Revision 2: no raw size field and no root records.
        var v2 = Index(2, w => Bricks(w, 2, new (uint, uint)[] { (0, 12) }));
        Expect(EndfieldIrradianceVolume.ParseIndex(v2).Bricks.Single().RawSize == 12, "revision 2 bricks are stored uncompressed");

        // A brick whose header and data do not add up is rejected.
        var bad = Index(3, w => { Bricks(w, 3, new (uint, uint)[] { (0, 10) }, dataDelta: 1); w.Write(0u); });
        Expect(Throws(() => EndfieldIrradianceVolume.ParseIndex(bad)), "header + data must equal the raw size");

        // v1 (older gacha layout): records naming a file, offset and size.
        var v1 = Build(w =>
        {
            w.Write(new byte[] { 0x43, 0, 0, 1 });
            w.Write(0u);
            w.Write(1u); w.Write(0u); w.Write(0u);
            w.Write(1u); Utf16(w, "iv_0_0_0.bytes");
            w.Write(2u);
            foreach (var (offset, size) in new (uint, uint)[] { (5, 7), (0, 5) })
            {
                w.Write(-32); w.Write(-32); w.Write(-32); w.Write(0u); w.Write(0u); w.Write(0x0503003Au); w.Write(0); w.Write(offset); w.Write(size);
            }
        });
        var old = EndfieldIrradianceVolume.ParseIndex(v1);
        Expect(old.Layout == "v1" && old.V1Records.Count == 2, "v1 records are read");
        Expect(EndfieldIrradianceVolume.Placement(old, new long[] { 12 })[0].Select(p => p.Offset).SequenceEqual(new uint[] { 0, 5 }), "v1 records are placed by offset");

        // Region: 44-byte header, then 16 bytes per grid point.
        var region = Build(w =>
        {
            w.Write(0x1000u); w.Write(44u);
            foreach (var f in new[] { 1f, 2f, 3f, 4f, 5f, 6f })
                w.Write(f);
            w.Write(2u); w.Write(3u); w.Write(4u);
            w.Write(new byte[2 * 3 * 4 * 16]);
        });
        var parsed = EndfieldIrradianceVolume.ParseRegion(region);
        Expect(parsed.SizeZ == 4 && parsed.CellBytes == 16 && parsed.BoundsMax[2] == 6f, "region headers and cells are read");
        Expect(Throws(() => EndfieldIrradianceVolume.ParseRegion(region.Append((byte)0).ToArray())), "a region with a partial cell is rejected");
        Console.WriteLine("Irradiance volume tests passed.");
    }

    private static byte[] Index(byte revision, Action<BinaryWriter> rest) => Build(w =>
    {
        w.Write(new byte[] { revision, 0, 0, 3 });
        w.Write(1u); Utf16(w, "under_construction");
        w.Write(2u);
        w.Write(0u); w.Write(0u);
        w.Write(0x487379AAu); w.Write(1u); w.Write(0u);
        w.Write(2u); Utf16(w, "iv_0_0.bytes"); Utf16(w, "iv_1215527338_0.bytes");
        w.Write(5u); w.Write(2u);
        for (var i = 0; i < 8; i++)
            w.Write((uint)i);
        w.Write(2u);
        w.Write(0u); w.Write(0u);
        w.Write(0u); w.Write(0x487379AAu);
        rest(w);
    });

    private static void Bricks(BinaryWriter w, int revision, (uint Offset, uint Size)[] bricks, int dataDelta = 0)
    {
        w.Write((uint)bricks.Length);
        foreach (var (offset, size) in bricks)
        {
            w.Write(new byte[] { 62, 62, 58, 1 });
            w.Write(7u);
            w.Write(offset);
            w.Write(size);
            if (revision >= 3)
                w.Write(size);
            w.Write(4u);
            w.Write(size - 4 + (uint)dataDelta);
            w.Write(0u);
            w.Write(-1);
        }
    }

    private static void Utf16(BinaryWriter w, string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text);
        w.Write((uint)bytes.Length);
        w.Write(bytes);
    }

    private static byte[] Build(Action<BinaryWriter> write)
    {
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            write(writer);
        return stream.ToArray();
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException("Irradiance volume: " + message);
    }
}
