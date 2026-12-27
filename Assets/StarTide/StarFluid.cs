using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tide
{
    // Stateless view of the battle grid. One texel maps to exactly one cell.
    // Replays and fast-forward can render the last tick directly.
    public sealed class StarFluid : IDisposable
    {
        const int Size = Battle.GridSize;
        const int Groups = (Size + 7) / 8;
        const int HaloSize = Size / 4, HaloGroups = (HaloSize + 7) / 8;
        readonly ComputeShader _shader;
        readonly ComputeBuffer _cells;
        ComputeBuffer _trailOffsets;
        readonly Vector4[] _guards = new Vector4[4], _targets = new Vector4[4];
        // The desktop -mobileUI switch exercises the same shaders as the APK.
        internal static bool TexturePath => TideGame.MobileUI || !SystemInfo.supportsComputeShaders;
        // A CPU renderer can take more than a second per frame to evaluate
        // the distance field. Only the image changes. The simulation and
        // ownership checks for covering trails always use the original grid.
        internal static bool SoftwareRaster { get; } = IsSoftwareRaster();
        private static bool IsSoftwareRaster()
        {
            if (Application.platform != RuntimePlatform.Android) return false;
            string gpu = SystemInfo.graphicsDeviceName ?? "";
            return gpu.IndexOf("SwiftShader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        internal static int FieldSize => SoftwareRaster ? Size / 2 : Size;
        internal (ComputeBuffer buffer, Texture2D texture) Cells => (_cells, _cellTex);
        readonly RenderTexture _horizontal, _coverage, _image, _zones, _edgeA, _edgeB;
        readonly Texture2D _cellTex;
        Texture2D _offsetTex;
        readonly RenderTexture _noise;
        readonly Material _raster;
        readonly Mesh _triangle;
        readonly MaterialPropertyBlock _props;
        readonly CommandBuffer _commands;
        readonly int _reduce, _blurX, _blurY, _seed, _jump, _render;
        Battle _lastBattle;
        int _lastTick = -1;
        bool _disposed;

        public StarFluid()
        {
            bool raster = TexturePath;
            if (!SoftwareRaster)
            {
                _horizontal = Surface("StarTide horizontal coverage", raster, HaloSize);
                _coverage = Surface("StarTide local coverage", raster, HaloSize);
                _zones = Surface("StarTide land weights", raster, HaloSize);
                _edgeA = Surface("StarTide edge sites", raster, HaloSize);
                _edgeB = Surface("StarTide nearest sites", raster, HaloSize);
            }
            _image = Surface("StarTide territory", raster, FieldSize);
            var sky = Resources.Load<Texture2D>("EclipseSky");
            var trails = new Vector4(Battle.ShortTrail, Battle.StormTrail, Battle.OrbTrail, 0);
            if (raster)
            {
                var shader = Resources.Load<Shader>("StarFluidMobile");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing StarFluidMobile shader");
                _raster = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _triangle = new Mesh
                {
                    name = "StarTide field triangle", hideFlags = HideFlags.HideAndDontSave,
                    vertices = new[] { new Vector3(-1,-1,0), new Vector3(3,-1,0), new Vector3(-1,3,0) },
                    triangles = new[] { 0, 1, 2 }
                };
                _triangle.UploadMeshData(true);
                _raster.SetInteger("_Size", Size);
                _raster.SetVector("_TrailSeconds", trails);
                _raster.SetTexture("_Sky", sky);
                _cellTex = Words("StarTide cells", Size);
                _raster.SetTexture("_CellTex", _cellTex);
                if (!SoftwareRaster) _noise = Surface("StarTide currents", true);
                _props = new MaterialPropertyBlock();
                _commands = new CommandBuffer { name = "StarTide territory" };
                return;
            }

            var asset = Resources.Load<ComputeShader>("StarFluid");
            if (!asset) throw new InvalidOperationException("Missing StarFluid.compute");
            _shader = UnityEngine.Object.Instantiate(asset);
            _reduce = _shader.FindKernel("Reduce");
            _blurX = _shader.FindKernel("BlurX");
            _blurY = _shader.FindKernel("BlurY");
            _seed = _shader.FindKernel("SeedBoundary");
            _jump = _shader.FindKernel("Jump");
            _render = _shader.FindKernel("Render");
            _shader.SetTexture(_render, "_Sky", sky);
            _shader.SetInt("_Size", Size);
            _shader.SetVector("_TrailSeconds", trails);

            _cells = new ComputeBuffer(Size * Size, sizeof(uint), ComputeBufferType.Structured);
        }

        public Texture Render(Battle battle)
        {
            if (_disposed || battle == null) return null;
            if (battle == _lastBattle && battle.tick == _lastTick && _image.IsCreated())
                return _image;

            // Unity can discard render surfaces on a display mode change.
            if (!SoftwareRaster)
            {
                if (!_horizontal.IsCreated()) _horizontal.Create();
                if (!_coverage.IsCreated()) _coverage.Create();
                if (!_zones.IsCreated()) _zones.Create();
                if (!_edgeA.IsCreated()) _edgeA.Create();
                if (!_edgeB.IsCreated()) _edgeB.Create();
            }
            if (!_image.IsCreated()) _image.Create();
            foreach (var b in battle.bases)
            {
                int t = b.team;
                bool active = b.alive && battle.winner == -1;
                _guards[t] = new Vector4(b.p.x * Size, b.p.y * Size, active ? b.DefenseGridRadiusSq : -1, 0);
                int i = b.defenseCell;
                _targets[t] = active && i >= 0
                    ? new Vector4(i % Size + .5f, i / Size + .5f, battle.cells[i] & 7u, 0)
                    : Vector4.zero;
            }
            if (_raster != null) Rasterize(battle);
            else Dispatch(battle);
            _lastBattle = battle;
            _lastTick = battle.tick;
            return _image;
        }

        void Dispatch(Battle battle)
        {
            _cells.SetData(battle.cells);
            _shader.SetVectorArray("_Guards", _guards);
            _shader.SetVectorArray("_Targets", _targets);
            _shader.SetInt("_Tick", battle.tick);
            _shader.SetInt("_Collecting", battle.CollectingLights && battle.winner < 0 ? 1 : 0);
            _shader.SetBuffer(_reduce, "_Cells", _cells);
            _shader.SetTexture(_reduce, "_Output", _coverage);
            _shader.Dispatch(_reduce, HaloGroups, HaloGroups, 1);
            _shader.SetTexture(_blurX, "_Coverage", _coverage);
            _shader.SetTexture(_blurX, "_Output", _horizontal);
            _shader.Dispatch(_blurX, HaloGroups, HaloGroups, 1);
            _shader.SetTexture(_blurY, "_Coverage", _horizontal);
            _shader.SetTexture(_blurY, "_Original", _coverage);
            _shader.SetTexture(_blurY, "_Output", _zones);
            _shader.Dispatch(_blurY, HaloGroups, HaloGroups, 1);
            // Find distances to the visible front at quarter resolution. Only
            // the shading uses these weights, never collision or scoring.
            _shader.SetTexture(_seed, "_Zones", _zones);
            _shader.SetTexture(_seed, "_Output", _edgeA);
            _shader.Dispatch(_seed, HaloGroups, HaloGroups, 1);
            var src = _edgeA;
            var dst = _edgeB;
            for (int stride = 32; stride >= 1; stride >>= 1)
            {
                _shader.SetInt("_Stride", stride);
                _shader.SetTexture(_jump, "_Sites", src);
                _shader.SetTexture(_jump, "_Output", dst);
                _shader.Dispatch(_jump, HaloGroups, HaloGroups, 1);
                (src, dst) = (dst, src);
            }
            _shader.SetTexture(_render, "_Sites", src);
            _shader.SetBuffer(_render, "_Cells", _cells);
            var offsets = battle.TrailOffsets;
            if (offsets != null)
            {
                _trailOffsets ??= new ComputeBuffer(offsets.Length, sizeof(uint), ComputeBufferType.Structured);
                _trailOffsets.SetData(offsets);
            }
            // Unity requires a bound buffer even when the kernel skips reads.
            _shader.SetInt("_HasTrailOffsets", offsets == null ? 0 : 1);
            _shader.SetBuffer(_render, "_TrailOffsets", offsets == null ? _cells : _trailOffsets);
            _shader.SetTexture(_render, "_Zones", _zones);
            _shader.SetTexture(_render, "_Output", _image);
            _shader.Dispatch(_render, Groups, Groups, 1);
        }

        // GLES 3.0 has neither storage buffers nor compute dispatch. Upload
        // the native little-endian grid without iterating a million cells in
        // C#. Linear, unmipped RGBA8 preserves all four bytes of every word.
        static Texture2D Words(string name, int size) =>
            new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };

        enum Pass { Noise, Reduce, BlurX, BlurY, Seed, Jump, Render, Compact }

        void Draw(Pass pass, RenderTexture target)
        {
            _commands.SetRenderTarget(target);
            _commands.SetViewport(new Rect(0, 0, target.width, target.height));
            _commands.DrawMesh(_triangle, Matrix4x4.identity, _raster, 0, (int)pass, _props);
            _props.Clear();
        }

        void PrepareField()
        {
            // Only the fixed, world-space part of the turbulence is cached.
            if (!_noise.IsCreated())
            {
                _noise.Create();
                Draw(Pass.Noise, _noise);
            }
            Draw(Pass.Reduce, _coverage);
            _props.SetTexture("_Coverage", _coverage);
            Draw(Pass.BlurX, _horizontal);
            _props.SetTexture("_Coverage", _horizontal);
            _props.SetTexture("_Original", _coverage);
            Draw(Pass.BlurY, _zones);
            _props.SetTexture("_Zones", _zones);
            Draw(Pass.Seed, _edgeA);
            var src = _edgeA;
            var dst = _edgeB;
            for (int stride = 32; stride >= 1; stride >>= 1)
            {
                _props.SetInteger("_Stride", stride);
                _props.SetTexture("_Sites", src);
                Draw(Pass.Jump, dst);
                (src, dst) = (dst, src);
            }
            _props.SetTexture("_NoiseTex", _noise);
            _props.SetTexture("_Sites", src);
            _props.SetTexture("_Zones", _zones);
        }

        void Rasterize(Battle battle)
        {
            _cellTex.SetPixelData(battle.cells, 0);
            _cellTex.Apply(false);
            var offsets = battle.TrailOffsets;
            if (offsets != null)
            {
                _offsetTex ??= Words("StarTide trail teams", HaloSize);
                _offsetTex.SetPixelData(offsets, 0);
                _offsetTex.Apply(false);
            }
            _commands.Clear();
            _commands.DisableScissorRect();
            if (!SoftwareRaster) PrepareField();
            _props.SetVectorArray("_Guards", _guards);
            _props.SetVectorArray("_Targets", _targets);
            _props.SetInteger("_Tick", battle.tick);
            _props.SetInteger("_Collecting", battle.CollectingLights && battle.winner < 0 ? 1 : 0);
            _props.SetInteger("_HasTrailOffsets", offsets == null ? 0 : 1);
            _props.SetTexture("_OffsetTex", offsets == null ? _cellTex : _offsetTex);
            Draw(SoftwareRaster ? Pass.Compact : Pass.Render, _image);
            Graphics.ExecuteCommandBuffer(_commands);
        }

        static RenderTexture Surface(string name, bool raster, int size = Size)
        {
            return new RenderTexture(size, size, 0, raster || size == Size ? RenderTextureFormat.ARGB32 : RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name, enableRandomWrite = !raster,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
        }

        internal void Reset()
        {
            _lastBattle = null;
            _lastTick = -1;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Reset();
            _commands?.Release();
            _cells?.Release();
            _trailOffsets?.Release();
            DestroyAsset(_noise);
            DestroyAsset(_cellTex);
            DestroyAsset(_offsetTex);
            DestroyAsset(_raster);
            DestroyAsset(_triangle);
            DestroyAsset(_horizontal);
            DestroyAsset(_coverage);
            DestroyAsset(_zones);
            DestroyAsset(_edgeA);
            DestroyAsset(_edgeB);
            DestroyAsset(_image);
            DestroyAsset(_shader);
        }

        static void DestroyAsset(UnityEngine.Object asset)
        {
            if (!asset) return;
            if (asset is RenderTexture rt) rt.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }
    }
}
