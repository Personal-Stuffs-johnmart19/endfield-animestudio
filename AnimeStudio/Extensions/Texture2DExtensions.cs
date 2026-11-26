using System;
using System.Buffers;
using System.IO;
using K4os.Hash.xxHash;
using SkiaSharp;

namespace AnimeStudio
{
    public static class Texture2DExtensions
    {
        public static string GetImageHash(this Texture2D m_Texture2D)
        {
            var image = m_Texture2D.ConvertToImage(true);
            var hashstring = "";
            if (image != null)
            {
                try
                {
                    // TODO: be not only for png's since people may not always use that format, but in the end the hash is still unique and different from the raw data one
                    using var ms = new MemoryStream();
                    image.WriteToStream(ms, ImageFormat.Png);
                    ms.Position = 0;
                    Span<byte> span = ms.GetBuffer().AsSpan(0, (int)ms.Length);
                    var hash = XXH64.DigestOf(span);
                    hashstring = hash.ToString("x");
                }
                catch
                {
                    hashstring = "";
                }

                image.Dispose();
            }

            return hashstring;
        }

        public static SKBitmap ConvertToImage(this Texture2D m_Texture2D, bool flip)
        {
            return ConvertToImage(new Texture2DConverter(m_Texture2D), m_Texture2D.m_Width, m_Texture2D.m_Height, flip);
        }

        public static SKBitmap ConvertRawToImage(TextureFormat textureFormat, int width, int height, byte[] data, bool flip)
        {
            return ConvertToImage(new Texture2DConverter(textureFormat, width, height, data), width, height, flip);
        }

        private static SKBitmap ConvertToImage(Texture2DConverter converter, int width, int height, bool flip)
        {
            byte[] buff = ArrayPool<byte>.Shared.Rent(width * height * 4);
            try
            {
                if (!converter.DecodeTexture2D(buff))
                {
                    return null;
                }

                var image = ImageExtensions.CreateBitmapFromBgra(buff, width, height);
                if (!flip)
                {
                    return image;
                }

                using (image)
                {
                    return image.FlipVertical();
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buff, true);
            }
        }

        public static MemoryStream ConvertToStream(this Texture2D m_Texture2D, ImageFormat imageFormat, bool flip)
        {
            var image = ConvertToImage(m_Texture2D, flip);
            if (image != null)
            {
                using (image)
                {
                    return image.ConvertToStream(imageFormat);
                }
            }
            return null;
        }
    }
}
