using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide
{
    // On software GLES each individual IMGUI sprite incurs a round trip to
    // the renderer. Submit adjacent sprites together, retaining their order.
    // Text, GUI clipping groups and non-atlas images delimit batches.
    internal sealed class GuiSprites : IDisposable
    {
        struct Quad
        {
            internal Vector2 top, right, bottom;
            internal Rect uv;
            internal Color color;
        }

        readonly Dictionary<Texture2D, Rect> _uv;
        readonly Material _material;
        readonly Texture2D _atlas;
        readonly Quad[] _items;
        int _count;
        float _offset;

        internal GuiSprites(params Texture2D[] sprites)
        {
            if (!StarFluid.SoftwareRaster) return;
            var shader = Resources.Load<Shader>("GuiSprites");
            if (!shader || !shader.isSupported) return;
            _uv = new Dictionary<Texture2D, Rect>();
            _items = new Quad[512];
            var white = Texture2D.whiteTexture;
            if (sprites.Length > 0)
            {
                // These textures are baked in memory once when a match starts.
                // Pack before releasing their CPU copies. No GPU readback.
                var sources = new Texture2D[sprites.Length + 1];
                Array.Copy(sprites, sources, sprites.Length);
                var dot = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                for (int i = 0; i < 16; ++i) dot.SetPixel(i % 4, i / 4, Color.white);
                dot.Apply(false);
                sources[sprites.Length] = dot;
                _atlas = new Texture2D(4, 4, TextureFormat.RGBA32, false)
                {
                    name = "StarTide GUI sprites", wrapMode = TextureWrapMode.Clamp
                };
                var packed = _atlas.PackTextures(sources, 4, 2048, true);
                UnityEngine.Object.Destroy(dot);
                foreach (var sprite in sprites) sprite.Apply(false, true);
                if (packed == null || packed.Length != sources.Length) return;
                for (int i = 0; i < sprites.Length; ++i) _uv[sprites[i]] = packed[i];
                Rect fill = packed[sprites.Length];
                _uv[white] = new Rect(fill.center, Vector2.zero);
            }
            else _uv[white] = new Rect(0, 0, 1, 1);
            _material = new Material(shader) { mainTexture = _atlas ? _atlas : white,
                                               hideFlags = HideFlags.HideAndDontSave };
        }

        internal void SetArena(Matrix4x4 viewport)
        {
            if (!_material) return;
            _offset = ArenaView.OriginX;
            Vector3 lo = viewport.MultiplyPoint3x4(new Vector3(_offset, 0, 0));
            Vector3 hi = viewport.MultiplyPoint3x4(new Vector3(_offset + ArenaView.Size, ArenaView.Size, 0));
            _material.SetVector("_Bounds", new Vector4(lo.x, lo.y, hi.x, hi.y));
        }

        internal void Draw(Rect rect, Texture2D tex)
        {
            if (!_material || !_uv.TryGetValue(tex, out var uv))
            {
                Flush();
                GUI.DrawTexture(rect, tex);
                return;
            }
            if (_count == _items.Length) Flush();
            var m = GUI.matrix;
            ref Quad q = ref _items[_count++];
            q.top = m.MultiplyPoint3x4(new Vector3(rect.x + _offset, rect.y, 0));
            q.right = new Vector2(m.m00, m.m10) * rect.width;
            q.bottom = new Vector2(m.m01, m.m11) * rect.height;
            q.uv = uv;
            q.color = GUI.color;
        }

        // OnGUI supplies a translated, uniformly scaled canvas. The GL pass
        // writes clip coordinates explicitly on both GLES and desktop.
        internal static void SetViewport(Material material, Matrix4x4 canvas)
        {
            float sx = 2f / Screen.width, sy = -2f / Screen.height;
            material.SetVector("_Scale", new Vector4(sx * canvas.m00, sy * canvas.m11,
                sx * canvas.m03 - 1, sy * canvas.m13 + 1));
        }

        internal void Flush()
        {
            if (_count == 0) return;
            SetViewport(_material, Matrix4x4.identity);
            _material.SetPass(0);
            GL.Begin(GL.QUADS);
            for (int i = 0; i < _count; ++i)
            {
                ref Quad q = ref _items[i];
                var uv = q.uv;
                GL.Color(q.color);
                Vertex(q.top, uv.xMin, uv.yMax);
                Vertex(q.top + q.right, uv.xMax, uv.yMax);
                Vertex(q.top + q.right + q.bottom, uv.xMax, uv.yMin);
                Vertex(q.top + q.bottom, uv.xMin, uv.yMin);
            }
            GL.End();
            _count = 0;
        }

        static void Vertex(Vector2 p, float u, float v)
        {
            GL.TexCoord2(u, v);
            GL.Vertex3(p.x, p.y, 0);
        }

        public void Dispose()
        {
            if (_material) UnityEngine.Object.Destroy(_material);
            if (_atlas) UnityEngine.Object.Destroy(_atlas);
        }
    }
}
