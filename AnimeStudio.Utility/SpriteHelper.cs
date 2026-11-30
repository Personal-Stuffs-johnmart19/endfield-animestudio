using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Rectangle = System.Drawing.Rectangle;

namespace AnimeStudio
{
    /// <summary>The texture a Sprite's pixels come from, and the rectangle AnimeStudio cuts out of it.</summary>
    public sealed class SpriteSource
    {
        public Texture2D Texture { get; init; }
        /// <summary>The SpriteAtlas that supplied the texture, or null when the Sprite's own render data did.</summary>
        public SpriteAtlas Atlas { get; init; }
        public Rectf TextureRect { get; init; }
        public Vector2 TextureRectOffset { get; init; }
        public float DownscaleMultiplier { get; init; }
        public SpriteSettings Settings { get; init; }

        /// <summary>True when the texture is resized to <see cref="ScaledWidth"/> x <see cref="ScaledHeight"/> before the crop.</summary>
        public bool Downscaled => DownscaleMultiplier > 0f && DownscaleMultiplier != 1f;
        public int ScaledWidth => Downscaled ? (int)(Texture.m_Width / DownscaleMultiplier) : Texture.m_Width;
        public int ScaledHeight => Downscaled ? (int)(Texture.m_Height / DownscaleMultiplier) : Texture.m_Height;

        /// <summary>The cut rectangle in Unity's bottom-up image of the (scaled) texture.</summary>
        public Rectangle BottomUpRect
        {
            get
            {
                var rectX = (int)Math.Floor(TextureRect.x);
                var rectY = (int)Math.Floor(TextureRect.y);
                var rectRight = Math.Min((int)Math.Ceiling(TextureRect.x + TextureRect.width), ScaledWidth);
                var rectBottom = Math.Min((int)Math.Ceiling(TextureRect.y + TextureRect.height), ScaledHeight);
                return new Rectangle(rectX, rectY, rectRight - rectX, rectBottom - rectY);
            }
        }

        /// <summary>The same rectangle in the top-down image, the orientation of an exported Texture2D PNG.</summary>
        public Rectangle TopDownRect
        {
            get
            {
                var rect = BottomUpRect;
                return new Rectangle(rect.X, ScaledHeight - rect.Bottom, rect.Width, rect.Height);
            }
        }
    }

    /// <summary>How the cut rectangle is turned into the Sprite image, in the top-down orientation.</summary>
    public enum SpriteCropTransform
    {
        None,
        FlipX,
        FlipY,
        Rotate180,
        RotateClockwise90,
        RotateCounterClockwise90,
    }

    /// <summary>
    /// A Sprite image expressed over its texture: crop <see cref="SpriteSource.TopDownRect"/>
    /// out of the top-down (scaled) texture, apply <see cref="Transform"/>, set every
    /// pixel of <see cref="ClearRows"/> to transparent black, and set every fully
    /// transparent pixel of <see cref="ZeroRows"/> to transparent black. The result
    /// equals <see cref="SpriteHelper.GetImage"/> pixel for pixel.
    /// </summary>
    public sealed class SpriteCropPlan
    {
        public SpriteSource Source { get; init; }
        public SpriteCropTransform Transform { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        /// <summary>Rows of the result with cleared pixels (outside a Tight mesh): <c>[y, x0, length0, x1, length1, ...]</c>.</summary>
        public IReadOnlyList<int[]> ClearRows { get; init; }
        /// <summary>
        /// Rows of fully transparent pixels whose color is cleared, in the same form.
        /// Skia rendering preserves the color of transparent pixels inside the mesh.
        /// </summary>
        public IReadOnlyList<int[]> ZeroRows { get; init; }
    }

    public static class SpriteHelper
    {
        /// <summary>The texture and rectangle a Sprite is cut from, or null when neither its render data nor its atlas resolves one.</summary>
        public static SpriteSource GetSource(this Sprite m_Sprite)
        {
            if (m_Sprite.m_SpriteAtlas != null && m_Sprite.m_SpriteAtlas.TryGet(out var m_SpriteAtlas))
            {
                if (m_SpriteAtlas.m_RenderDataMap.TryGetValue(m_Sprite.m_RenderDataKey, out var spriteAtlasData) && spriteAtlasData.texture.TryGet(out var m_Texture2D))
                {
                    return new SpriteSource
                    {
                        Texture = m_Texture2D,
                        Atlas = m_SpriteAtlas,
                        TextureRect = spriteAtlasData.textureRect,
                        TextureRectOffset = spriteAtlasData.textureRectOffset,
                        DownscaleMultiplier = spriteAtlasData.downscaleMultiplier,
                        Settings = spriteAtlasData.settingsRaw,
                    };
                }
            }
            else
            {
                if (m_Sprite.m_RD.texture.TryGet(out var m_Texture2D))
                {
                    return new SpriteSource
                    {
                        Texture = m_Texture2D,
                        TextureRect = m_Sprite.m_RD.textureRect,
                        TextureRectOffset = m_Sprite.m_RD.textureRectOffset,
                        DownscaleMultiplier = m_Sprite.m_RD.downscaleMultiplier,
                        Settings = m_Sprite.m_RD.settingsRaw,
                    };
                }
            }
            return null;
        }

        public static SKBitmap GetImage(this Sprite m_Sprite)
        {
            var source = m_Sprite.GetSource();
            if (source == null)
            {
                return null;
            }

            var rect = ValidateCrop(source, m_Sprite.m_Name);
            using var texture = DecodeScaledTexture(source);
            if (texture == null)
            {
                return null;
            }

            using var crop = texture.Crop(ToSkiaRect(rect));
            // Unpack the bottom-up crop before applying the mesh in Unity's coordinates.
            using var unpacked = source.Settings.packed == 1
                ? source.Settings.packingRotation switch
                {
                    SpritePackingRotation.FlipHorizontal => crop.FlipHorizontal(),
                    SpritePackingRotation.FlipVertical => crop.FlipVertical(),
                    SpritePackingRotation.Rotate180 => crop.Rotate180(),
                    SpritePackingRotation.Rotate90 => crop.Rotate270(),
                    _ => null,
                }
                : null;
            var image = unpacked ?? crop;
            var mask = GetTightMask(m_Sprite, source, image.Width, image.Height);
            if (mask != null)
            {
                ApplyTightMask(image, mask);
            }
            return image.FlipVertical();
        }

        /// <summary>Describe the sprite without decoding its source texture.</summary>
        public static SpriteCropPlan GetCropPlan(this Sprite m_Sprite)
        {
            var source = m_Sprite.GetSource();
            if (source == null)
            {
                return null;
            }

            var rect = ValidateCrop(source, m_Sprite.m_Name);
            var transform = source.Settings.packed == 1
                ? source.Settings.packingRotation switch
                {
                    SpritePackingRotation.FlipHorizontal => SpriteCropTransform.FlipX,
                    SpritePackingRotation.FlipVertical => SpriteCropTransform.FlipY,
                    SpritePackingRotation.Rotate180 => SpriteCropTransform.Rotate180,
                    // Converting from bottom-up to top-down reverses the direction of a quarter turn.
                    SpritePackingRotation.Rotate90 => SpriteCropTransform.RotateClockwise90,
                    _ => SpriteCropTransform.None,
                }
                : SpriteCropTransform.None;
            var (width, height, _) = TransformOf(transform, rect.Width, rect.Height);
            var mask = GetTightMask(m_Sprite, source, width, height);
            return new SpriteCropPlan
            {
                Source = source,
                Transform = transform,
                Width = width,
                Height = height,
                ClearRows = GetClearRows(mask, width, height),
                ZeroRows = Array.Empty<int[]>(),
            };
        }

        /// <summary>Reconstruct a crop document over the scaled texture in exported orientation.</summary>
        public static SKBitmap RenderCropPlan(SpriteCropPlan plan)
        {
            using var texture = DecodeScaledTexture(plan.Source);
            if (texture == null)
            {
                return null;
            }

            using var topDown = texture.FlipVertical();
            using var crop = topDown.Crop(ToSkiaRect(plan.Source.TopDownRect));
            var (width, height, sourceOf) = TransformOf(plan.Transform, crop.Width, crop.Height);
            var pixels = crop.ConvertToBytes() ?? throw new InvalidDataException("The sprite crop has no pixel buffer.");
            if (plan.Transform != SpriteCropTransform.None)
            {
                var original = pixels;
                pixels = new byte[original.Length];
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var (sourceX, sourceY) = sourceOf(x, y);
                        Buffer.BlockCopy(original, (sourceY * crop.Width + sourceX) * 4, pixels, (y * width + x) * 4, 4);
                    }
                }
            }

            ApplyRuns(pixels, width, plan.ClearRows, onlyTransparent: false);
            ApplyRuns(pixels, width, plan.ZeroRows, onlyTransparent: true);
            return ImageExtensions.CreateBitmapFromBgra(pixels, width, height);
        }

        private static Rectangle ValidateCrop(SpriteSource source, string spriteName)
        {
            var rect = source.BottomUpRect;
            var width = source.ScaledWidth;
            var height = source.ScaledHeight;
            if (rect.Width <= 0 || rect.Height <= 0 || rect.X < 0 || rect.Y < 0 || rect.Right > width || rect.Bottom > height ||
                (long)width * height > int.MaxValue / 4)
            {
                throw new InvalidDataException(
                    $"Sprite {spriteName} cuts {rect} outside its {width}x{height} texture {source.Texture.m_Name}");
            }
            return rect;
        }

        private static SKRectI ToSkiaRect(Rectangle rect) => new SKRectI(rect.Left, rect.Top, rect.Right, rect.Bottom);

        private static SKBitmap DecodeScaledTexture(SpriteSource source)
        {
            // Use the same bottom-up sampling order for both views, including interpolation rounding.
            var texture = source.Texture.ConvertToImage(false);
            if (texture == null || !source.Downscaled)
            {
                return texture;
            }

            using (texture)
            {
                return texture.Resize(source.ScaledWidth, source.ScaledHeight);
            }
        }

        private static (int Width, int Height, Func<int, int, (int X, int Y)> Source) TransformOf(SpriteCropTransform transform, int width, int height)
        {
            return transform switch
            {
                SpriteCropTransform.None => (width, height, (x, y) => (x, y)),
                SpriteCropTransform.FlipX => (width, height, (x, y) => (width - 1 - x, y)),
                SpriteCropTransform.FlipY => (width, height, (x, y) => (x, height - 1 - y)),
                SpriteCropTransform.Rotate180 => (width, height, (x, y) => (width - 1 - x, height - 1 - y)),
                SpriteCropTransform.RotateClockwise90 => (height, width, (x, y) => (y, height - 1 - x)),
                SpriteCropTransform.RotateCounterClockwise90 => (height, width, (x, y) => (width - 1 - y, x)),
                _ => throw new ArgumentOutOfRangeException(nameof(transform)),
            };
        }

        private static byte[] GetTightMask(Sprite sprite, SpriteSource source, int width, int height)
        {
            if (source.Settings.packingMode != SpritePackingMode.Tight)
            {
                return null;
            }

            try
            {
                using var path = BuildSpritePath(sprite, source.TextureRectOffset, GetTriangles(sprite.m_RD));
                using var mask = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
                using var canvas = new SKCanvas(mask);
                using var paint = new SKPaint
                {
                    Color = SKColors.White,
                    IsAntialias = false,
                    Style = SKPaintStyle.Fill,
                };
                canvas.Clear(SKColors.Transparent);
                canvas.DrawPath(path, paint);
                return mask.ConvertToBytes() ?? throw new InvalidDataException("The tight mask has no pixel buffer.");
            }
            catch (Exception e)
            {
                Logger.Warning($"{sprite.m_Name} Unable to render the packed sprite correctly.\n{e}");
                return null;
            }
        }

        private static void ApplyTightMask(SKBitmap image, byte[] mask)
        {
            var pixels = image.ConvertToBytes() ?? throw new InvalidDataException("The sprite has no pixel buffer.");
            for (var offset = 0; offset < pixels.Length; offset += 4)
            {
                if (mask[offset + 3] == 0)
                {
                    pixels.AsSpan(offset, 4).Clear();
                }
            }
            ImageExtensions.CopyBgraToBitmap(pixels, image);
        }

        private static IReadOnlyList<int[]> GetClearRows(byte[] mask, int width, int height)
        {
            if (mask == null)
            {
                return Array.Empty<int[]>();
            }

            var rows = new List<int[]>();
            var runs = new List<int>();
            for (var y = 0; y < height; y++)
            {
                // The bitmap path draws in the bottom-up view; runs are in result order.
                var rowAlpha = ((height - 1 - y) * width * 4) + 3;
                runs.Clear();
                runs.Add(y);
                for (var x = 0; x < width;)
                {
                    if (mask[rowAlpha + x * 4] != 0)
                    {
                        x++;
                        continue;
                    }

                    var start = x;
                    do
                    {
                        x++;
                    }
                    while (x < width && mask[rowAlpha + x * 4] == 0);
                    runs.Add(start);
                    runs.Add(x - start);
                }
                if (runs.Count > 1)
                {
                    rows.Add(runs.ToArray());
                }
            }
            return rows;
        }

        private static void ApplyRuns(byte[] pixels, int width, IReadOnlyList<int[]> rows, bool onlyTransparent)
        {
            foreach (var row in rows)
            {
                for (var i = 1; i + 1 < row.Length; i += 2)
                {
                    var range = pixels.AsSpan((row[0] * width + row[i]) * 4, row[i + 1] * 4);
                    if (!onlyTransparent)
                    {
                        range.Clear();
                        continue;
                    }

                    for (var offset = 0; offset < range.Length; offset += 4)
                    {
                        if (range[offset + 3] == 0)
                        {
                            range.Slice(offset, 4).Clear();
                        }
                    }
                }
            }
        }

        private static SKPath BuildSpritePath(Sprite m_Sprite, Vector2 textureRectOffset, Vector2[][] triangles)
        {
            var scale = m_Sprite.m_PixelsToUnits;
            var offsetX = m_Sprite.m_Rect.width * m_Sprite.m_Pivot.X - textureRectOffset.X;
            var offsetY = m_Sprite.m_Rect.height * m_Sprite.m_Pivot.Y - textureRectOffset.Y;
            using var builder = new SKPathBuilder
            {
                FillType = SKPathFillType.Winding
            };

            foreach (var triangle in triangles)
            {
                if (triangle.Length == 0)
                {
                    continue;
                }

                builder.MoveTo(triangle[0].X * scale + offsetX, triangle[0].Y * scale + offsetY);
                for (int i = 1; i < triangle.Length; i++)
                {
                    builder.LineTo(triangle[i].X * scale + offsetX, triangle[i].Y * scale + offsetY);
                }
                builder.Close();
            }

            return builder.Detach();
        }

        private static Vector2[][] GetTriangles(SpriteRenderData m_RD)
        {
            if (m_RD.vertices != null) //5.6 down
            {
                var vertices = m_RD.vertices.Select(x => (Vector2)x.pos).ToArray();
                var triangleCount = m_RD.indices.Length / 3;
                var triangles = new Vector2[triangleCount][];
                for (int i = 0; i < triangleCount; i++)
                {
                    var first = m_RD.indices[i * 3];
                    var second = m_RD.indices[i * 3 + 1];
                    var third = m_RD.indices[i * 3 + 2];
                    var triangle = new[] { vertices[first], vertices[second], vertices[third] };
                    triangles[i] = triangle;
                }
                return triangles;
            }
            else //5.6 and up
            {
                var triangles = new List<Vector2[]>();
                var m_VertexData = m_RD.m_VertexData;
                var m_Channel = m_VertexData.m_Channels[0]; //kShaderChannelVertex
                var m_Stream = m_VertexData.m_Streams[m_Channel.stream];
                using (var vertexReader = new EndianBinaryReader(new MemoryStream(m_VertexData.m_DataSize), EndianType.LittleEndian))
                {
                    using (var indexReader = new EndianBinaryReader(new MemoryStream(m_RD.m_IndexBuffer), EndianType.LittleEndian))
                    {
                        foreach (var subMesh in m_RD.m_SubMeshes)
                        {
                            vertexReader.BaseStream.Position = m_Stream.offset + subMesh.firstVertex * m_Stream.stride + m_Channel.offset;

                            var vertices = new Vector2[subMesh.vertexCount];
                            for (int v = 0; v < subMesh.vertexCount; v++)
                            {
                                vertices[v] = new Vector3(vertexReader.ReadSingle(), vertexReader.ReadSingle(), vertexReader.ReadSingle());
                                vertexReader.BaseStream.Position += m_Stream.stride - 12;
                            }

                            indexReader.BaseStream.Position = subMesh.firstByte;

                            var triangleCount = subMesh.indexCount / 3u;
                            for (int i = 0; i < triangleCount; i++)
                            {
                                var first = indexReader.ReadUInt16() - subMesh.firstVertex;
                                var second = indexReader.ReadUInt16() - subMesh.firstVertex;
                                var third = indexReader.ReadUInt16() - subMesh.firstVertex;
                                var triangle = new[] { vertices[first], vertices[second], vertices[third] };
                                triangles.Add(triangle);
                            }
                        }
                    }
                }
                return triangles.ToArray();
            }
        }
    }
}
