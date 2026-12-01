#nullable enable
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>Deterministic GUIDs and fileIDs, so separate runs over different bundles reference each other's assets.</summary>
    internal static class UnityProjectIds
    {
        /// <summary>A Unity asset GUID (32 lowercase hex digits) for a key.</summary>
        public static string Guid(string key)
        {
            var hash = MD5.HashData(Encoding.UTF8.GetBytes(key));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static string AssetGuid(string serializedFile, long pathId) => Guid($"object|{serializedFile.ToLowerInvariant()}|{pathId}");

        public static string SceneGuid(string serializedFile) => Guid($"scene|{serializedFile.ToLowerInvariant()}");

        public static string AssemblyGuid(string assembly)
        {
            if (assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                assembly = assembly[..^4];
            return Guid($"assembly|{assembly.ToLowerInvariant()}");
        }

        /// <summary>
        /// The fileID Unity gives a MonoBehaviour class inside a precompiled assembly: the first four bytes (little endian)
        /// of MD4("s\0\0\0" + namespace + class name).
        /// </summary>
        public static int ScriptFileId(string? @namespace, string className)
        {
            var hash = Md4.Hash(Encoding.UTF8.GetBytes("s\0\0\0" + (@namespace ?? "") + className));
            return BinaryPrimitives.ReadInt32LittleEndian(hash);
        }

        /// <summary>MD4 (RFC 1320), which .NET does not provide.</summary>
        internal static class Md4
        {
            public static byte[] Hash(byte[] input)
            {
                var length = input.Length;
                var padded = new byte[((length + 8) / 64 + 1) * 64];
                Array.Copy(input, padded, length);
                padded[length] = 0x80;
                BinaryPrimitives.WriteUInt64LittleEndian(padded.AsSpan(padded.Length - 8), (ulong)length * 8);

                uint a = 0x67452301, b = 0xefcdab89, c = 0x98badcfe, d = 0x10325476;
                var x = new uint[16];
                for (var block = 0; block < padded.Length; block += 64)
                {
                    for (var i = 0; i < 16; i++)
                        x[i] = BinaryPrimitives.ReadUInt32LittleEndian(padded.AsSpan(block + i * 4));
                    uint aa = a, bb = b, cc = c, dd = d;
                    foreach (var k in new[] { 0, 4, 8, 12 })
                    {
                        a = Rotate(a + F(b, c, d) + x[k], 3);
                        d = Rotate(d + F(a, b, c) + x[k + 1], 7);
                        c = Rotate(c + F(d, a, b) + x[k + 2], 11);
                        b = Rotate(b + F(c, d, a) + x[k + 3], 19);
                    }
                    foreach (var k in new[] { 0, 1, 2, 3 })
                    {
                        a = Rotate(a + G(b, c, d) + x[k] + 0x5a827999, 3);
                        d = Rotate(d + G(a, b, c) + x[k + 4] + 0x5a827999, 5);
                        c = Rotate(c + G(d, a, b) + x[k + 8] + 0x5a827999, 9);
                        b = Rotate(b + G(c, d, a) + x[k + 12] + 0x5a827999, 13);
                    }
                    foreach (var k in new[] { 0, 2, 1, 3 })
                    {
                        a = Rotate(a + H(b, c, d) + x[k] + 0x6ed9eba1, 3);
                        d = Rotate(d + H(a, b, c) + x[k + 8] + 0x6ed9eba1, 9);
                        c = Rotate(c + H(d, a, b) + x[k + 4] + 0x6ed9eba1, 11);
                        b = Rotate(b + H(c, d, a) + x[k + 12] + 0x6ed9eba1, 15);
                    }
                    a += aa;
                    b += bb;
                    c += cc;
                    d += dd;
                }
                var result = new byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0), a);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), b);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), c);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), d);
                return result;
            }

            private static uint F(uint x, uint y, uint z) => (x & y) | (~x & z);
            private static uint G(uint x, uint y, uint z) => (x & y) | (x & z) | (y & z);
            private static uint H(uint x, uint y, uint z) => x ^ y ^ z;
            private static uint Rotate(uint value, int shift) => (value << shift) | (value >> (32 - shift));
        }
    }
}
