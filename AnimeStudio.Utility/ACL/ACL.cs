using System;
using System.IO;
using System.Runtime.InteropServices;
using AnimeStudio.PInvoke;

namespace ACLLibs
{
    public struct DecompressedClip
    {
        public IntPtr Values;
        public int ValuesCount;
        public IntPtr Times;
        public int TimesCount;
    }
    public static class ACL
    {
        private const string DLL_NAME = "AnimeStudio.ACL.MHY";
        static ACL()
        {
            DllLoader.PreloadDll(DLL_NAME);
        }
        public static void DecompressClip(byte[] data, out float[] values, out float[] times)
        {
            var decompressedClip = new DecompressedClip();
            DecompressClip(data, ref decompressedClip);

            values = new float[decompressedClip.ValuesCount];
            Marshal.Copy(decompressedClip.Values, values, 0, decompressedClip.ValuesCount);

            times = new float[decompressedClip.TimesCount];
            Marshal.Copy(decompressedClip.Times, times, 0, decompressedClip.TimesCount);

            Dispose(ref decompressedClip);
        }

        #region importfunctions

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void DecompressClip(byte[] data, ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        #endregion
    }

    public static class SRACL
    {
        private const string DLL_NAME = "AnimeStudio.ACL.SR";
        static SRACL()
        {
            // x64 only, so it lives in the application directory rather than in x86/x64.
            DllLoader.PreloadDll(DLL_NAME, archSpecific: false);
        }
        public static void DecompressClip(byte[] data, out float[] values, out float[] times)
        {
            int alignment = 16;
            IntPtr raw = Marshal.AllocHGlobal(data.Length + alignment);
            IntPtr aligned = new IntPtr((raw.ToInt64() + alignment - 1) & ~(alignment - 1));
            var decompressedClip = new DecompressedClip();

            try
            {
                Marshal.Copy(data, 0, aligned, data.Length);
                DecompressClip(aligned, ref decompressedClip);
            } finally
            {
                Marshal.FreeHGlobal(raw);
            }

            values = new float[decompressedClip.ValuesCount];
            Marshal.Copy(decompressedClip.Values, values, 0, decompressedClip.ValuesCount);

            times = new float[decompressedClip.TimesCount];
            Marshal.Copy(decompressedClip.Times, times, 0, decompressedClip.TimesCount);

            Dispose(ref decompressedClip);
        }

        #region importfunctions

        // This one is the acl 1.x uniformly-sampled decoder; its export is named DecompressClip.
        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void DecompressClip(nint data, ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        #endregion
    }

    public static class DBACL
    {
        private const string DLL_NAME = "AnimeStudio.ACL.DB";
        private const string DLL_NAME_ZZZ = "AnimeStudio.ACL.ZZZ";
        private const string DLL_NAME_ZZZ_V2 = "AnimeStudio.ACL.ZZZV2";
        static DBACL()
        {
            // x64 only, so they live in the application directory rather than in x86/x64.
            DllLoader.PreloadDll(DLL_NAME, archSpecific: false);
            DllLoader.PreloadDll(DLL_NAME_ZZZ, archSpecific: false);
            DllLoader.PreloadDll(DLL_NAME_ZZZ_V2, archSpecific: false);
        }
        private static IntPtr AlignAndCopyData(byte[] data, out IntPtr base_ptr)
        {
            base_ptr = IntPtr.Zero;
            if (data == null || data.Length == 0)
            {
                return IntPtr.Zero;
            }
            base_ptr = Marshal.AllocHGlobal(data.Length + 15);
            var dataAligned = new IntPtr((base_ptr.ToInt64() + 15) & ~15L);
            Marshal.Copy(data, 0, dataAligned, data.Length);
            return dataAligned;
        }

        public static void DecompressTracksV2(byte[] transform_data, byte[] scalar_data, byte[] db, byte[] db_bulk_data, out float[] values, out float[] times)
        {
            var decompressedClip = new DecompressedClip();
            var transformPtr = AlignAndCopyData(transform_data, out var transformAllocation);
            var scalarPtr = AlignAndCopyData(scalar_data, out var scalarAllocation);
            var databasePtr = AlignAndCopyData(db, out var databaseAllocation);
            var bulkPtr = AlignAndCopyData(db_bulk_data, out var bulkAllocation);
            try
            {
                DecompressTracksZZZV2(transformPtr, transform_data?.Length ?? 0,
                    scalarPtr, scalar_data?.Length ?? 0,
                    databasePtr, db?.Length ?? 0,
                    bulkPtr, db_bulk_data?.Length ?? 0, ref decompressedClip);

                var error = Marshal.PtrToStringAnsi(GetLastDecompressErrorZZZV2());
                if (!string.IsNullOrEmpty(error))
                    throw new InvalidDataException("ZZZ ACL: " + error);
                if (decompressedClip.ValuesCount <= 0 || decompressedClip.TimesCount <= 0)
                    throw new InvalidDataException("ZZZ ACL returned no samples.");

                values = new float[decompressedClip.ValuesCount];
                times = new float[decompressedClip.TimesCount];
                Marshal.Copy(decompressedClip.Values, values, 0, values.Length);
                Marshal.Copy(decompressedClip.Times, times, 0, times.Length);
            }
            finally
            {
                DisposeZZZV2(ref decompressedClip);
                Marshal.FreeHGlobal(transformAllocation);
                Marshal.FreeHGlobal(scalarAllocation);
                Marshal.FreeHGlobal(databaseAllocation);
                Marshal.FreeHGlobal(bulkAllocation);
            }
        }
        public static void DecompressTracks(byte[] data, byte[] db, out float[] values, out float[] times, bool isZZZ = false)
        {
            var decompressedClip = new DecompressedClip();

            var dataPtr = Marshal.AllocHGlobal(data.Length + 8);
            var dataAligned = new IntPtr(16 * (((long)dataPtr + 15) / 16));
            Marshal.Copy(data, 0, dataAligned, data.Length);

            var dbPtr = Marshal.AllocHGlobal(db.Length + 8);
            var dbAligned = new IntPtr(16 * (((long)dbPtr + 15) / 16));
            Marshal.Copy(db, 0, dbAligned, db.Length);

            // The native side builds both debug_database_streamer instances directly from
            // the "streamer" argument (medium bulk at the pointer, low bulk behind it
            // aligned to 4). With a null pointer they stay uninitialized,
            // database_context::initialize() fails, and the decompression contexts end
            // up initialized without the database: Root/Motion curves decode as
            // zero/garbage and muscle scalars keep their coarse quantization noise.
            var streamer = IntPtr.Zero;
            if (!isZZZ && TryGetDatabaseBulkOffset(db, out var bulkDataOffset))
            {
                streamer = new IntPtr(dbAligned.ToInt64() + bulkDataOffset);
            }

            if (isZZZ)
            {
                DecompressTracksZZZ(dataAligned, dbAligned, streamer, ref decompressedClip);
            }
            else
            {
                DecompressTracks(dataAligned, dbAligned, streamer, ref decompressedClip);
            }

            Marshal.FreeHGlobal(dataPtr);
            Marshal.FreeHGlobal(dbPtr);

            values = new float[decompressedClip.ValuesCount];
            Marshal.Copy(decompressedClip.Values, values, 0, decompressedClip.ValuesCount);

            times = new float[decompressedClip.TimesCount];
            Marshal.Copy(decompressedClip.Times, times, 0, decompressedClip.TimesCount);

            if (isZZZ)
            {
                DisposeZZZ(ref decompressedClip);
            }
            else
            {
                Dispose(ref decompressedClip);
            }
        }

        /// <summary>
        /// Decompresses one stock ACL 2.x compressed_tracks blob with no database, as stored in the
        /// Endfield AnimClipAclCompressedBuffer. The header is validated before the native call because
        /// the decoder trusts it. The blob is copied into a 16-byte aligned buffer followed by zeroed
        /// padding: after a qvvf blob the native entry point probes for a trailing scalar blob, and the
        /// zero padding makes that probe fail its tag check instead of reading foreign memory.
        /// </summary>
        public static void DecompressStandaloneTracks(byte[] tracks, bool transform, out float[] values, out int sampleCount)
        {
            values = Array.Empty<float>();
            sampleCount = 0;
            if (tracks == null || tracks.Length == 0)
                return;

            const int headerSize = 32;
            const int trailingPadding = 64;
            if (tracks.Length < headerSize)
                throw new InvalidDataException($"ACL tracks blob is {tracks.Length} bytes, shorter than its {headerSize}-byte header.");
            var declaredSize = BitConverter.ToUInt32(tracks, 0);
            var tag = BitConverter.ToUInt32(tracks, 8);
            var version = BitConverter.ToUInt16(tracks, 12);
            var trackType = tracks[15];
            var trackCount = BitConverter.ToUInt32(tracks, 16);
            var samples = BitConverter.ToUInt32(tracks, 20);
            if (tag != 0xAC11AC11)
                throw new InvalidDataException($"ACL tracks tag 0x{tag:X8} is not 0xAC11AC11.");
            if (declaredSize < headerSize || declaredSize > tracks.Length)
                throw new InvalidDataException($"ACL tracks blob declares {declaredSize} bytes but {tracks.Length} were provided.");
            if (version < 7 || version > 10)
                throw new InvalidDataException($"ACL tracks version {version} is outside the ACL 2.0-2.1 range supported by AnimeStudio.ACL.DB.");
            var expectedType = transform ? 12 : 0; // track_type8::qvvf / track_type8::float1f
            if (trackType != expectedType)
                throw new InvalidDataException($"ACL tracks type {trackType} does not match the expected type {expectedType}.");
            var stride = transform ? 10L : 1L;
            var expectedValues = (long)samples * trackCount * stride;
            if (expectedValues > int.MaxValue)
                throw new InvalidDataException($"ACL tracks declare {samples} samples of {trackCount} tracks, which is too large.");

            var dataBase = Marshal.AllocHGlobal(tracks.Length + 15 + trailingPadding);
            var dbBase = Marshal.AllocHGlobal(128 + 15);
            var decompressedClip = new DecompressedClip();
            try
            {
                var data = new IntPtr((dataBase.ToInt64() + 15) & ~15L);
                var db = new IntPtr((dbBase.ToInt64() + 15) & ~15L);
                unsafe
                {
                    new Span<byte>((void*)data, tracks.Length + trailingPadding).Clear();
                    new Span<byte>((void*)db, 128).Clear();
                }
                Marshal.Copy(tracks, 0, data, tracks.Length);

                DecompressTracks(data, db, IntPtr.Zero, ref decompressedClip);
                if (decompressedClip.ValuesCount != expectedValues || decompressedClip.TimesCount != samples)
                    throw new InvalidDataException($"ACL decoder returned {decompressedClip.ValuesCount} values in {decompressedClip.TimesCount} samples; expected {expectedValues} in {samples}.");

                values = new float[decompressedClip.ValuesCount];
                if (values.Length > 0)
                    Marshal.Copy(decompressedClip.Values, values, 0, values.Length);
                sampleCount = (int)samples;
            }
            finally
            {
                if (decompressedClip.Values != IntPtr.Zero || decompressedClip.Times != IntPtr.Zero)
                    Dispose(ref decompressedClip);
                Marshal.FreeHGlobal(dataBase);
                Marshal.FreeHGlobal(dbBase);
            }
        }

        // Serialized database layout (acl): [raw_buffer_header: 8 bytes, size + hash]
        // [database_header: 56 bytes, tag 0xAC11DB01 first] [chunk descriptions: 8 * (numChunks0 + numChunks1)]
        // [clip metadata: 8 * numClips]. When the bulk data is not stored inline the clip reader
        // re-appends the streamed bulk right behind that structure, so its offset is the end
        // of the serialized structure:
        //   bulk offset = 8 + 56 + 8 * (numChunks0 + numChunks1 + numClips)
        // Field offsets within the database byte array (little endian): tag @ 8,
        // misc_packed @ 14 (bit 0 = bulk data inline), numChunks0 @ 16, numChunks1 @ 20,
        // numClips @ 28, bulk_data_size @ 40 / 44.
        private static bool TryGetDatabaseBulkOffset(byte[] db, out long bulkDataOffset)
        {
            bulkDataOffset = 0;
            if (db == null || db.Length < 64)
                return false;

            if (BitConverter.ToUInt32(db, 8) != 0xAC11DB01)
                return false;

            if ((BitConverter.ToUInt16(db, 14) & 1) != 0)
                return false;   // bulk data inline: keep the current behavior

            var numChunks0 = BitConverter.ToUInt32(db, 16);
            var numChunks1 = BitConverter.ToUInt32(db, 20);
            var numClips = BitConverter.ToUInt32(db, 28);
            var mediumSize = BitConverter.ToUInt32(db, 40);
            var lowSize = BitConverter.ToUInt32(db, 44);

            bulkDataOffset = 64 + 8L * ((long)numChunks0 + numChunks1 + numClips);

            // the native side reads the medium bulk at the pointer and the low bulk right
            // behind it (aligned to 4); keep both inside the buffer
            var mediumEnd = (mediumSize + 3L) & ~3L;
            return bulkDataOffset + mediumEnd + lowSize <= db.Length;
        }

        #region importfunctions

        // Both DLLs are built from the same dllmain.cpp, so they share this signature.
        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void DecompressTracks(nint data, nint db, nint streamer, ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl)]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME_ZZZ, CallingConvention = CallingConvention.Cdecl, EntryPoint = "DecompressTracks")]
        private static extern void DecompressTracksZZZ(nint data, nint db, nint streamer, ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME_ZZZ, CallingConvention = CallingConvention.Cdecl, EntryPoint = "Dispose")]
        private static extern void DisposeZZZ(ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME_ZZZ_V2, CallingConvention = CallingConvention.Cdecl, EntryPoint = "DecompressTracksZZZ")]
        private static extern void DecompressTracksZZZV2(nint transform_tracks, int transform_size,
            nint scalar_tracks, int scalar_size, nint database, int database_size,
            nint bulk_data, int bulk_size, ref DecompressedClip decompressedClip);
        [DllImport(DLL_NAME_ZZZ_V2, CallingConvention = CallingConvention.Cdecl, EntryPoint = "GetLastDecompressError")]
        private static extern nint GetLastDecompressErrorZZZV2();
        [DllImport(DLL_NAME_ZZZ_V2, CallingConvention = CallingConvention.Cdecl, EntryPoint = "Dispose")]
        private static extern void DisposeZZZV2(ref DecompressedClip decompressedClip);

        #endregion
    }
}
