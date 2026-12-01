using System;
using System.Buffers.Binary;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>How a global-metadata.dat file was stored.</summary>
    public enum Il2CppMetadataWrapping
    {
        /// <summary>Plain Unity metadata.</summary>
        None,

        /// <summary>
        /// Arknights: Endfield Android: header words 2..67 XOR 0x66666666, bytes [4096, 20480) of every 64 KiB block
        /// XOR 0x66, and the magic and version words replaced.
        /// </summary>
        EndfieldAndroid,
    }

    /// <summary>Recognizes and unwraps global-metadata.dat files.</summary>
    public static class Il2CppMetadataFile
    {
        public const uint Magic = 0xFAB11BAF;

        private const uint EndfieldHeaderKey = 0x66666666;
        private const byte EndfieldBodyKey = 0x66;
        private const int EndfieldHeaderWords = 68;
        private const int EndfieldBlockSize = 64 * 1024;
        private const int EndfieldBlockXorStart = 4096;
        private const int EndfieldBlockXorEnd = 20480;
        private const int EndfieldMetadataVersion = 29;

        /// <summary>Identifies the storage of <paramref name="data"/> without changing it.</summary>
        public static Il2CppMetadataWrapping Detect(ReadOnlySpan<byte> data)
        {
            if (data.SequenceEqual("T_T  T_T"u8))
                throw new FormatException("This package contains an eight-byte global-metadata.dat placeholder. A matching IL2CPP metadata dump is required for managed decompilation.");
            if (data.Length < EndfieldHeaderWords * 4)
                throw new FormatException($"Metadata is {data.Length} bytes, shorter than an IL2CPP header.");

            if (BinaryPrimitives.ReadUInt32LittleEndian(data) == Magic)
                return Il2CppMetadataWrapping.None;

            // The v29 header is 68 words; its first section (string literals) starts right after it.
            var firstSectionOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8)) ^ EndfieldHeaderKey;
            if (firstSectionOffset == EndfieldHeaderWords * 4)
                return Il2CppMetadataWrapping.EndfieldAndroid;

            throw new FormatException($"Metadata magic 0x{BinaryPrimitives.ReadUInt32LittleEndian(data):X8} is not IL2CPP and matches no known wrapping.");
        }

        /// <summary>Returns plain metadata, unwrapping a copy when needed. Plain input is returned as is.</summary>
        public static byte[] Unwrap(byte[] data, out Il2CppMetadataWrapping wrapping)
        {
            wrapping = Detect(data);
            if (wrapping == Il2CppMetadataWrapping.None)
                return data;

            var plain = (byte[])data.Clone();
            var span = plain.AsSpan();
            BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4), EndfieldMetadataVersion);
            for (var word = 2; word < EndfieldHeaderWords; word++)
            {
                var slot = span.Slice(word * 4, 4);
                BinaryPrimitives.WriteUInt32LittleEndian(slot, BinaryPrimitives.ReadUInt32LittleEndian(slot) ^ EndfieldHeaderKey);
            }

            for (long block = 0; block < plain.Length; block += EndfieldBlockSize)
            {
                var start = block + EndfieldBlockXorStart;
                var end = Math.Min(block + EndfieldBlockXorEnd, plain.Length);
                for (var i = start; i < end; i++)
                    plain[i] ^= EndfieldBodyKey;
            }

            return plain;
        }
    }
}
