using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>
    /// The materials the effects draw with. The game ships no shader compiler and none of our own
    /// shaders, so every one of these is a fixed-function shader written as text: the engine builds
    /// those at run time on any graphics card. That limits what a pixel can do (no maths per pixel
    /// beyond a few multiply and add stages), and the effects are designed around it.
    /// </summary>
    internal static class FxMaterials
    {
        private const string Head = " Properties { _MainTex (\"\", 2D) = \"white\" {} _Mask (\"\", 2D) = \"white\" {} _Color (\"\", Color) = (1,1,1,1) } SubShader { ";
        private const string Channels = " BindChannels { Bind \"vertex\", vertex Bind \"color\", color Bind \"texcoord\", texcoord } ";

        /// <summary>Texture times vertex colour, blended over the scene, depth tested: rain, splashes, glows.</summary>
        internal static Material WorldBlend(Texture tex) { return Make("Hidden/Kex/WorldBlend", "Tags { \"Queue\"=\"Transparent\" \"IgnoreProjector\"=\"True\" } Pass { Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        /// <summary>
        /// Standing water. Two passes over the puddle's shape (<c>_Mask</c>, second texture
        /// coordinates): the ground under the water darkened toward _Color by _Color's alpha, then the
        /// mirrored world (<c>_MainTex</c>, first coordinates: where the water lies on screen) added
        /// as light, as much as the vertex colour says (how much the water reflects at that angle).
        /// </summary>
        internal static Material Puddle(Texture mask)
        {
            const string twoUv = " BindChannels { Bind \"vertex\", vertex Bind \"color\", color Bind \"texcoord\", texcoord0 Bind \"texcoord1\", texcoord1 } ";
            const string maskUv = " BindChannels { Bind \"vertex\", vertex Bind \"color\", color Bind \"texcoord1\", texcoord0 } ";
            Material m = Make("Hidden/Kex/Puddle", "Tags { \"Queue\"=\"Transparent-120\" \"IgnoreProjector\"=\"True\" } "
                + "Pass { Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + maskUv
                + "SetTexture [_Mask] { constantColor [_Color] combine constant, texture * primary } "
                + "SetTexture [_Mask] { constantColor [_Color] combine previous, previous * constant } } "
                + "Pass { Blend SrcAlpha One ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + twoUv
                + "SetTexture [_MainTex] { combine texture * primary, primary } "
                + "SetTexture [_Mask] { combine previous, texture * previous } } }", null);
            m.SetTexture("_Mask", mask);
            return m;
        }

        /// <summary>
        /// A layer over the sky: drawn after the map's own sky and before everything see-through, at
        /// the far end of the view, so the whole map stands in front of it.
        /// </summary>
        internal static Material Sky(Texture tex) { return Make("Hidden/Kex/Sky", "Tags { \"Queue\"=\"Transparent-400\" \"IgnoreProjector\"=\"True\" } Pass { Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        /// <summary>The same, added to the scene: light.</summary>
        internal static Material WorldAdd(Texture tex) { return Make("Hidden/Kex/WorldAdd", "Tags { \"Queue\"=\"Transparent+10\" \"IgnoreProjector\"=\"True\" } Pass { Blend SrcAlpha One ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        /// <summary>Screen space, no depth: drops on the lens, drawn over the finished picture.</summary>
        internal static Material ScreenBlend(Texture tex) { return Make("Hidden/Kex/ScreenBlend", "Pass { Blend SrcAlpha OneMinusSrcAlpha ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        /// <summary>Alpha blended over everything already drawn by the same camera (drawn last, never hidden).</summary>
        internal static Material OnTop(Texture tex) { return Make("Hidden/Kex/OnTop", "Tags { \"Queue\"=\"Overlay\" \"IgnoreProjector\"=\"True\" } Pass { Blend SrcAlpha OneMinusSrcAlpha ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        internal static Material ScreenAdd(Texture tex) { return Make("Hidden/Kex/ScreenAdd", "Pass { Blend SrcAlpha One ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off }" + Channels + "SetTexture [_MainTex] { combine texture * primary } } }", tex); }

        /// <summary>A whole-screen copy times a constant (_Color): exposure and plain copies.</summary>
        internal static Material Scale() { return Make("Hidden/Kex/Scale", "Pass { ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off } SetTexture [_MainTex] { constantColor [_Color] combine texture * constant } } }", null); }

        /// <summary>
        /// The tone curve. With x = picture times _Color, the three stages give 2x - x*x: a straight
        /// line near black that bends over smoothly and reaches white where x is 1. Fed with half the
        /// exposure, brightness up to twice "white" still has room on screen before it clips.
        /// </summary>
        internal static Material ToneCurve()
        {
            return Make("Hidden/Kex/Tone", "Pass { ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off } "
                + "SetTexture [_MainTex] { constantColor [_Color] combine texture * constant } "
                + "SetTexture [_MainTex] { combine one - previous * previous } "
                + "SetTexture [_MainTex] { constantColor [_Color] combine texture * constant + previous } } }", null);
        }

        /// <summary>Keeps only what is brighter than _Color (the bloom threshold).</summary>
        internal static Material BrightPass() { return Make("Hidden/Kex/Bright", "Pass { ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off } SetTexture [_MainTex] { constantColor [_Color] combine texture - constant } } }", null); }

        /// <summary>Adds a picture times _Color onto the target: blur taps and the bloom itself.</summary>
        internal static Material AddScaled() { return Make("Hidden/Kex/AddScaled", "Pass { Blend One One ZTest Always ZWrite Off Cull Off Lighting Off Fog { Mode Off } SetTexture [_MainTex] { constantColor [_Color] combine texture * constant } } }", null); }

        /// <summary>Lit by the scene's lights per vertex, one colour: debris chips and shell casings.</summary>
        internal static Material Lit(Color color)
        {
            Material m = Make("Hidden/Kex/Lit", "Pass { Material { Diffuse [_Color] Ambient [_Color] } Lighting On SetTexture [_MainTex] { combine texture * primary DOUBLE } } }", null);
            m.color = color;
            return m;
        }

        /// <summary>One flat colour that lights itself: embers thrown by a blast, glowing as they cool.</summary>
        internal static Material Glow(Color color)
        {
            Material m = Make("Hidden/Kex/Glow", "Pass { Lighting Off Fog { Mode Off } SetTexture [_MainTex] { constantColor [_Color] combine constant } } }", null);
            m.color = color;
            return m;
        }

        /// <summary>
        /// One of CW Kex's own Direct3D 11 shaders (compiled programs, shipped next to the shader pack),
        /// or null: another renderer, the file is not there, or the engine does not take it.
        /// <paramref name="direct3D9Too"/>: the file has Direct3D 9 programs as well and may be used there.
        /// </summary>
        internal static Material Direct3D11(string file, bool direct3D9Too = false)
        {
            string version = SystemInfo.graphicsDeviceVersion;
            bool nine = direct3D9Too && version != null && version.StartsWith("Direct3D 9", System.StringComparison.Ordinal);
            if (!Dx11.ShaderPack.OnDirect3D11 && !nine) return null;
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(FxMaterials).Assembly.Location), "CWKex"), "d3d11");
                string path = System.IO.Path.Combine(dir, file);
                if (!System.IO.File.Exists(path)) return null;
#pragma warning disable 618
                var m = new Material(System.IO.File.ReadAllText(path));
#pragma warning restore 618
                m.hideFlags = HideFlags.HideAndDontSave;
                if (m.shader != null && m.shader.isSupported) return m;
                Object.Destroy(m);
                Plugin.Log.LogWarning("the engine does not accept " + file);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning(file + " could not be loaded: " + e.Message);
            }
            return null;
        }

        private static Material Make(string name, string body, Texture tex)
        {
#pragma warning disable 618 // building a material from shader text is the Unity 4 way, and the only one here
            var m = new Material("Shader \"" + name + "\" {" + Head + body + " }");
#pragma warning restore 618
            m.hideFlags = HideFlags.HideAndDontSave;
            if (tex != null) m.mainTexture = tex;
            return m;
        }
    }
}
