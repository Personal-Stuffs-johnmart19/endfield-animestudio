#nullable enable
using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.CLI.UnityProject
{
    /// <summary>
    /// A compilable stand-in for a game shader: its name and Properties block from the decompiled source, so materials
    /// keep and show every property, with a simple unlit pass that previews the main texture and colour. The decompiled
    /// programs are compiled for the player's graphics API and are written beside it as text.
    /// </summary>
    internal static class UnityShaderStub
    {
        private static readonly string[] MainTextures = { "_BaseMap", "_MainTex", "_BaseColorMap", "_AlbedoMap", "_Albedo", "_DiffuseMap", "_ColorMap" };
        private static readonly string[] MainColors = { "_BaseColor", "_Color", "_MainColor", "_TintColor", "_Tint" };

        public static string Build(Shader shader, string decompiled)
        {
            var name = Regex.Match(decompiled, "Shader\\s+\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value;
            if (name.Length == 0)
                name = string.IsNullOrEmpty(shader.m_Name) ? "Endfield/Unnamed" : shader.m_Name;
            var properties = PropertiesBlock(decompiled);
            var texture = MainTextures.FirstOrDefault(p => Declares(properties, p, "2D"));
            var color = MainColors.FirstOrDefault(p => Declares(properties, p, "Color"));

            var builder = new StringBuilder();
            builder.Append("// Preview stand-in written by AnimeStudio. The decompiled game shader is in the .decompiled.txt file beside this one.\n");
            builder.Append("Shader \"").Append(name).Append("\"\n{\n");
            builder.Append(properties ?? "Properties\n{\n}").Append('\n');
            builder.Append("SubShader\n{\nTags { \"RenderType\"=\"Opaque\" }\nPass\n{\nCGPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#include \"UnityCG.cginc\"\n");
            if (texture != null)
                builder.Append("sampler2D ").Append(texture).Append(";\nfloat4 ").Append(texture).Append("_ST;\n");
            if (color != null)
                builder.Append("fixed4 ").Append(color).Append(";\n");
            builder.Append("struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };\n");
            builder.Append("struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };\n");
            builder.Append("v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv");
            if (texture != null)
                builder.Append(" * ").Append(texture).Append("_ST.xy + ").Append(texture).Append("_ST.zw");
            builder.Append("; return o; }\n");
            builder.Append("fixed4 frag(v2f i) : SV_Target { fixed4 c = ").Append(texture != null ? $"tex2D({texture}, i.uv)" : "fixed4(1, 1, 1, 1)");
            if (color != null)
                builder.Append(" * ").Append(color);
            builder.Append("; return c; }\nENDCG\n}\n}\nFallback Off\n}\n");
            return builder.ToString();
        }

        private static bool Declares(string? properties, string name, string type) =>
            properties != null && Regex.IsMatch(properties, $"(^|\\s|\\]){Regex.Escape(name)}\\s*\\(\\s*\"(?:[^\"\\\\]|\\\\.)*\"\\s*,\\s*{type}\\b", RegexOptions.Multiline);

        /// <summary>The "Properties { ... }" block of the decompiled shader, matched by braces outside strings.</summary>
        internal static string? PropertiesBlock(string source)
        {
            var match = Regex.Match(source, "\\bProperties\\s*\\{");
            if (!match.Success)
                return null;
            var depth = 0;
            var inString = false;
            for (var i = match.Index + match.Length - 1; i < source.Length; i++)
            {
                var c = source[i];
                if (inString)
                {
                    if (c == '\\')
                        i++;
                    else if (c == '"')
                        inString = false;
                    continue;
                }
                if (c == '"')
                    inString = true;
                else if (c == '{')
                    depth++;
                else if (c == '}' && --depth == 0)
                    return source[match.Index..(i + 1)];
            }
            return null;
        }
    }
}
