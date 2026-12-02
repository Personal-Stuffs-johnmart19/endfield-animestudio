#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace AnimeStudio.GUI.Viewer
{
    using Vector3 = OpenTK.Mathematics.Vector3;
    using Vector4 = OpenTK.Mathematics.Vector4;

    /// <summary>
    /// Draws a <see cref="ViewerScene"/> with OpenGL 3.3 core: GPU (vertex shader) skinning, textured, two-sided Lambert lighting with alpha cutout, an
    /// optional wireframe, and a ground grid. Owns the GL objects of the scene it was given.
    /// </summary>
    internal sealed class ViewerRenderer : IDisposable
    {
        private const string MeshVertex = """
            #version 330 core
            layout(location = 0) in vec3 aPosition;
            layout(location = 1) in vec3 aNormal;
            layout(location = 2) in vec2 aUv;
            layout(location = 3) in vec4 aColor;
            layout(location = 4) in ivec4 aBones;
            layout(location = 5) in vec4 aWeights;
            uniform mat4 uModel;
            uniform int uSkinned;
            uniform samplerBuffer uPalette;
            uniform mat4 uView;
            uniform mat4 uProjection;
            out vec3 vNormal;
            out vec2 vUv;
            out vec4 vColor;
            mat4 Bone(int index)
            {
                int texel = index * 4;
                return mat4(texelFetch(uPalette, texel), texelFetch(uPalette, texel + 1), texelFetch(uPalette, texel + 2), texelFetch(uPalette, texel + 3));
            }
            void main()
            {
                // Linear blend skinning on the GPU: the palette holds bind pose * bone world per bone.
                mat4 model = uSkinned == 1
                    ? Bone(aBones.x) * aWeights.x + Bone(aBones.y) * aWeights.y + Bone(aBones.z) * aWeights.z + Bone(aBones.w) * aWeights.w
                    : uModel;
                vNormal = mat3(transpose(inverse(model))) * aNormal;
                vUv = aUv;
                vColor = aColor;
                gl_Position = uProjection * uView * model * vec4(aPosition, 1.0);
            }
            """;

        private const string MeshFragment = """
            #version 330 core
            in vec3 vNormal;
            in vec2 vUv;
            in vec4 vColor;
            uniform sampler2D uTexture;
            uniform int uHasTexture;
            uniform int uLighting;
            uniform vec3 uLight;
            uniform vec4 uFlat;
            uniform int uShading;
            uniform vec3 uTint;
            out vec4 fragColor;
            void main()
            {
                if (uFlat.a > 0.0)
                {
                    fragColor = uFlat;
                    return;
                }
                vec4 base = uHasTexture == 1 ? texture(uTexture, vUv) : vec4(0.78, 0.78, 0.8, 1.0);
                if (uShading == 1)
                {
                    // Eye: the texture is a premultiplied iris layer; composite it, tinted, over the eye white.
                    vec3 iris = base.a > 0.004 ? clamp(base.rgb / base.a, 0.0, 1.0) : vec3(0.0);
                    float cover = clamp(base.a * 4.0, 0.0, 1.0);
                    base = vec4(mix(vec3(0.97), iris * uTint, cover), 1.0);
                }
                base *= vColor;
                if (base.a < 0.08)
                    discard;
                float light = 1.0;
                if (uLighting == 1)
                {
                    vec3 n = normalize(vNormal);
                    light = 0.32 + 0.68 * abs(dot(n, normalize(uLight)));
                }
                fragColor = vec4(base.rgb * light, 1.0);
            }
            """;

        private sealed class GpuMesh
        {
            public int Vao, Vbo, Ebo, BoneVbo, WeightVbo, PaletteBuffer, PaletteTexture;
            public int PaletteVersion = -1;
            public required ViewerMesh Mesh;
        }

        private readonly List<GpuMesh> _meshes = new();
        private readonly List<int> _textures = new();
        private int _program, _gridVao, _gridVbo, _gridLines;
        private ViewerScene? _scene;

        public bool Wireframe { get; set; }
        public bool Textures { get; set; } = true;
        public bool Lighting { get; set; } = true;
        public bool Grid { get; set; } = true;
        public Color4 Background { get; set; } = new(0.17f, 0.18f, 0.2f, 1f);

        // Orbit camera.
        public Vector3 Target { get; set; }
        public float Distance { get; set; } = 3f;
        public float Yaw { get; set; } = MathF.PI / 4;
        public float Pitch { get; set; } = 0.45f;
        private float _sceneSize = 1f;

        public void Initialize()
        {
            _program = GL.CreateProgram();
            Attach(ShaderType.VertexShader, MeshVertex);
            Attach(ShaderType.FragmentShader, MeshFragment);
            GL.LinkProgram(_program);
            GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("The viewer shader did not link: " + GL.GetProgramInfoLog(_program));
            _gridVao = GL.GenVertexArray();
            _gridVbo = GL.GenBuffer();
        }

        /// <summary>The shader sources (ASCII only: the GL entry point is given the length in characters, not UTF-8 bytes).</summary>
        internal static IEnumerable<string> ShaderSources => new[] { MeshVertex, MeshFragment };

        private void Attach(ShaderType type, string source)
        {
            if (source.Any(c => c > 127))
                throw new InvalidOperationException($"The viewer {type} source has non-ASCII characters, which the driver would truncate.");
            var shader = GL.CreateShader(type);
            GL.ShaderSource(shader, source);
            GL.CompileShader(shader);
            GL.GetShader(shader, ShaderParameter.CompileStatus, out var compiled);
            if (compiled == 0)
                throw new InvalidOperationException($"The viewer {type} did not compile: " + GL.GetShaderInfoLog(shader));
            GL.AttachShader(_program, shader);
            GL.DeleteShader(shader);
        }

        /// <summary>Uploads a scene (replacing the previous one) and frames it.</summary>
        public void Load(ViewerScene scene)
        {
            ReleaseScene();
            _scene = scene;
            foreach (var texture in scene.Textures)
            {
                var id = GL.GenTexture();
                GL.BindTexture(TextureTarget.Texture2D, id);
                // Rows go in bottom-up so Unity's UV origin (bottom left) samples the image upright.
                var flipped = new byte[texture.Rgba.Length];
                var row = texture.Width * 4;
                for (var y = 0; y < texture.Height; y++)
                    System.Buffer.BlockCopy(texture.Rgba, y * row, flipped, (texture.Height - 1 - y) * row, row);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, texture.Width, texture.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, flipped);
                GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
                _textures.Add(id);
            }
            foreach (var mesh in scene.Meshes)
            {
                if (mesh.Indices.Length == 0)
                    continue;
                var gpu = new GpuMesh { Mesh = mesh, Vao = GL.GenVertexArray(), Vbo = GL.GenBuffer(), Ebo = GL.GenBuffer() };
                GL.BindVertexArray(gpu.Vao);
                GL.BindBuffer(BufferTarget.ArrayBuffer, gpu.Vbo);
                var source = mesh.Skinned && mesh.BindVertices != null ? mesh.BindVertices : mesh.Vertices;
                GL.BufferData(BufferTarget.ArrayBuffer, source.Length * sizeof(float), source, BufferUsageHint.StaticDraw);
                GL.BindBuffer(BufferTarget.ElementArrayBuffer, gpu.Ebo);
                GL.BufferData(BufferTarget.ElementArrayBuffer, mesh.Indices.Length * sizeof(int), mesh.Indices, BufferUsageHint.StaticDraw);
                var stride = ViewerMesh.Stride * sizeof(float);
                GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
                GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
                GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, 6 * sizeof(float));
                GL.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, stride, 8 * sizeof(float));
                for (var i = 0; i < 4; i++)
                    GL.EnableVertexAttribArray(i);
                if (mesh.Skinned && mesh.SkinIndices != null && mesh.SkinWeights != null)
                {
                    gpu.BoneVbo = GL.GenBuffer();
                    GL.BindBuffer(BufferTarget.ArrayBuffer, gpu.BoneVbo);
                    GL.BufferData(BufferTarget.ArrayBuffer, mesh.SkinIndices.Length * sizeof(int), mesh.SkinIndices, BufferUsageHint.StaticDraw);
                    GL.VertexAttribIPointer(4, 4, VertexAttribIntegerType.Int, 4 * sizeof(int), IntPtr.Zero);
                    GL.EnableVertexAttribArray(4);
                    gpu.WeightVbo = GL.GenBuffer();
                    GL.BindBuffer(BufferTarget.ArrayBuffer, gpu.WeightVbo);
                    GL.BufferData(BufferTarget.ArrayBuffer, mesh.SkinWeights.Length * sizeof(float), mesh.SkinWeights, BufferUsageHint.StaticDraw);
                    GL.VertexAttribPointer(5, 4, VertexAttribPointerType.Float, false, 4 * sizeof(float), 0);
                    GL.EnableVertexAttribArray(5);
                    gpu.PaletteBuffer = GL.GenBuffer();
                    gpu.PaletteTexture = GL.GenTexture();
                }
                _meshes.Add(gpu);
            }
            GL.BindVertexArray(0);
            Frame();
        }

        /// <summary>Uploads a skinned mesh's palette when its pose changed (16 floats per matrix, rows in memory order).</summary>
        private static void UploadPalette(GpuMesh gpu)
        {
            var palette = gpu.Mesh.Palette;
            var floats = new float[Math.Max(1, palette.Length) * 16];
            for (var i = 0; i < palette.Length; i++)
            {
                var m = palette[i];
                var o = i * 16;
                floats[o] = m.M11; floats[o + 1] = m.M12; floats[o + 2] = m.M13; floats[o + 3] = m.M14;
                floats[o + 4] = m.M21; floats[o + 5] = m.M22; floats[o + 6] = m.M23; floats[o + 7] = m.M24;
                floats[o + 8] = m.M31; floats[o + 9] = m.M32; floats[o + 10] = m.M33; floats[o + 11] = m.M34;
                floats[o + 12] = m.M41; floats[o + 13] = m.M42; floats[o + 14] = m.M43; floats[o + 15] = m.M44;
            }
            GL.BindBuffer(BufferTarget.TextureBuffer, gpu.PaletteBuffer);
            GL.BufferData(BufferTarget.TextureBuffer, floats.Length * sizeof(float), floats, BufferUsageHint.StreamDraw);
            GL.BindTexture(TextureTarget.TextureBuffer, gpu.PaletteTexture);
            GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32f, gpu.PaletteBuffer);
            gpu.PaletteVersion = gpu.Mesh.PaletteVersion;
        }

        /// <summary>Re-uploads the vertices of a rigid mesh whose positions changed (skinned meshes are posed by their palette).</summary>
        public void UpdateVertices(ViewerMesh mesh)
        {
            var gpu = _meshes.Find(m => ReferenceEquals(m.Mesh, mesh));
            if (gpu == null || gpu.PaletteBuffer != 0)
                return;
            GL.BindBuffer(BufferTarget.ArrayBuffer, gpu.Vbo);
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, mesh.Vertices.Length * sizeof(float), mesh.Vertices);
        }

        /// <summary>Points the camera at the whole scene and rebuilds the grid at the scene's scale and floor.</summary>
        public void Frame()
        {
            var bounds = _scene?.Bounds();
            var (min, max) = bounds ?? (new Vector3(-1), new Vector3(1));
            Target = (min + max) / 2;
            _sceneSize = MathF.Max(1e-3f, (max - min).Length);
            Distance = _sceneSize * 1.15f;
            BuildGrid(min.Y, _sceneSize);
        }

        private void BuildGrid(float floor, float size)
        {
            // A 20 x 20 grid of "nice" spacing under the scene.
            var step = MathF.Pow(10, MathF.Floor(MathF.Log10(size / 4)));
            var half = step * 10;
            var lines = new List<float>();
            for (var i = -10; i <= 10; i++)
            {
                var o = i * step;
                lines.AddRange(new[] { Target.X - half, floor, Target.Z + o, Target.X + half, floor, Target.Z + o });
                lines.AddRange(new[] { Target.X + o, floor, Target.Z - half, Target.X + o, floor, Target.Z + half });
            }
            _gridLines = lines.Count / 3;
            GL.BindVertexArray(_gridVao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, _gridVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, lines.Count * sizeof(float), lines.ToArray(), BufferUsageHint.StaticDraw);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
            GL.EnableVertexAttribArray(0);
            GL.BindVertexArray(0);
        }

        public Matrix4 View()
        {
            var eye = Target + Distance * new Vector3(MathF.Cos(Pitch) * MathF.Sin(Yaw), MathF.Sin(Pitch), MathF.Cos(Pitch) * MathF.Cos(Yaw));
            return Matrix4.LookAt(eye, Target, Vector3.UnitY);
        }

        public void Render(int width, int height)
        {
            GL.Viewport(0, 0, Math.Max(1, width), Math.Max(1, height));
            GL.ClearColor(Background);
            GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            GL.Enable(EnableCap.DepthTest);
            GL.Disable(EnableCap.CullFace);
            GL.UseProgram(_program);
            var view = View();
            var projection = Matrix4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(45), Math.Max(1, width) / (float)Math.Max(1, height),
                MathF.Max(1e-4f, Distance * 0.01f), Distance * 20 + _sceneSize * 10);
            GL.UniformMatrix4(GL.GetUniformLocation(_program, "uView"), false, ref view);
            GL.UniformMatrix4(GL.GetUniformLocation(_program, "uProjection"), false, ref projection);
            var eyeDirection = (Target - (Target + Distance * new Vector3(MathF.Cos(Pitch) * MathF.Sin(Yaw), MathF.Sin(Pitch), MathF.Cos(Pitch) * MathF.Cos(Yaw)))).Normalized();
            GL.Uniform3(GL.GetUniformLocation(_program, "uLight"), -eyeDirection + new Vector3(0.3f, 0.6f, 0.2f));
            GL.Uniform1(GL.GetUniformLocation(_program, "uTexture"), 0);
            GL.Uniform1(GL.GetUniformLocation(_program, "uPalette"), 1);
            GL.Uniform1(GL.GetUniformLocation(_program, "uSkinned"), 0);

            if (Grid && _gridLines > 0)
            {
                var identity = Matrix4.Identity;
                GL.UniformMatrix4(GL.GetUniformLocation(_program, "uModel"), false, ref identity);
                GL.Uniform4(GL.GetUniformLocation(_program, "uFlat"), new Vector4(0.36f, 0.38f, 0.42f, 1f));
                GL.BindVertexArray(_gridVao);
                GL.DrawArrays(PrimitiveType.Lines, 0, _gridLines);
            }

            GL.PolygonMode(TriangleFace.FrontAndBack, Wireframe ? PolygonMode.Line : PolygonMode.Fill);
            GL.Uniform4(GL.GetUniformLocation(_program, "uFlat"), Wireframe ? new Vector4(0.85f, 0.9f, 1f, 1f) : Vector4.Zero);
            GL.Uniform1(GL.GetUniformLocation(_program, "uLighting"), Lighting ? 1 : 0);
            GL.ActiveTexture(TextureUnit.Texture0);
            foreach (var gpu in _meshes)
            {
                var model = gpu.Mesh.World;
                GL.UniformMatrix4(GL.GetUniformLocation(_program, "uModel"), false, ref model);
                var skinned = gpu.PaletteBuffer != 0;
                if (skinned)
                {
                    if (gpu.PaletteVersion != gpu.Mesh.PaletteVersion || gpu.PaletteVersion < 0)
                        UploadPalette(gpu);
                    GL.ActiveTexture(TextureUnit.Texture1);
                    GL.BindTexture(TextureTarget.TextureBuffer, gpu.PaletteTexture);
                    GL.ActiveTexture(TextureUnit.Texture0);
                }
                GL.Uniform1(GL.GetUniformLocation(_program, "uSkinned"), skinned ? 1 : 0);
                GL.BindVertexArray(gpu.Vao);
                foreach (var part in gpu.Mesh.Parts)
                {
                    if (part.Shading == ViewerShading.Hidden)
                        continue;
                    GL.Uniform1(GL.GetUniformLocation(_program, "uShading"), part.Shading == ViewerShading.Eye ? 1 : 0);
                    GL.Uniform3(GL.GetUniformLocation(_program, "uTint"), part.Tint);
                    var textured = Textures && part.Texture >= 0 && part.Texture < _textures.Count;
                    GL.Uniform1(GL.GetUniformLocation(_program, "uHasTexture"), textured ? 1 : 0);
                    GL.BindTexture(TextureTarget.Texture2D, textured ? _textures[part.Texture] : 0);
                    GL.DrawElements(PrimitiveType.Triangles, part.Count, DrawElementsType.UnsignedInt, part.Start * sizeof(int));
                }
            }
            GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
            GL.BindVertexArray(0);
        }

        /// <summary>The current framebuffer as top-down RGBA bytes.</summary>
        public static byte[] ReadPixels(int width, int height)
        {
            var pixels = new byte[width * height * 4];
            GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
            var flipped = new byte[pixels.Length];
            var row = width * 4;
            for (var y = 0; y < height; y++)
                System.Buffer.BlockCopy(pixels, y * row, flipped, (height - 1 - y) * row, row);
            return flipped;
        }

        private void ReleaseScene()
        {
            foreach (var gpu in _meshes)
            {
                GL.DeleteVertexArray(gpu.Vao);
                GL.DeleteBuffer(gpu.Vbo);
                GL.DeleteBuffer(gpu.Ebo);
                if (gpu.PaletteBuffer != 0)
                {
                    GL.DeleteBuffer(gpu.BoneVbo);
                    GL.DeleteBuffer(gpu.WeightVbo);
                    GL.DeleteBuffer(gpu.PaletteBuffer);
                    GL.DeleteTexture(gpu.PaletteTexture);
                }
            }
            _meshes.Clear();
            foreach (var texture in _textures)
                GL.DeleteTexture(texture);
            _textures.Clear();
            _scene = null;
        }

        public void Dispose()
        {
            ReleaseScene();
            if (_program != 0)
                GL.DeleteProgram(_program);
            if (_gridVao != 0)
                GL.DeleteVertexArray(_gridVao);
            if (_gridVbo != 0)
                GL.DeleteBuffer(_gridVbo);
        }
    }
}
