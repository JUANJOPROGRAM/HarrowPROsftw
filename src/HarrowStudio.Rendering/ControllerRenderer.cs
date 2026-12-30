using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DXGI.AlphaMode;
using FillMode = Vortice.Direct3D11.FillMode;
using InputElementDescription = Vortice.Direct3D11.InputElementDescription;
using Filter = Vortice.Direct3D11.Filter;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;
using Blend = Vortice.Direct3D11.Blend;
using BlendDescription = Vortice.Direct3D11.BlendDescription;

namespace HarrowStudio.Rendering;

/// <summary>
/// Dibuja el mando con Direct3D 11: sombra proyectada, materiales físicos con suavizado de bordes,
/// halo de las luces y fondo degradado. Se crea en cualquier hilo y después se usa siempre desde uno.
/// </summary>
public sealed class ControllerRenderer : IDisposable
{
    private const uint ShadowSize = 2048, Samples = 4;
    private const Format Hdr = Format.R16G16B16A16_Float;
    private static readonly Vector3 Key = Vector3.Normalize(new Vector3(-.50f, .95f, .85f));

    private readonly ControllerScene _scene;
    private readonly List<IDisposable> _owned = [];
    private readonly List<IDisposable> _sized = [];
    private readonly Dictionary<Drawing, ID3D11ShaderResourceView> _textures = [];
    private readonly List<(Part Part, ID3D11Buffer Vertices, ID3D11Buffer Indices, ID3D11ShaderResourceView Surface, ID3D11ShaderResourceView Glow)> _parts = [];

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VertexShader _sceneVertex, _shadowVertex, _screenVertex;
    private readonly ID3D11PixelShader _scenePixel, _shellSolid, _shellDepth, _shellClear, _bright, _blur, _finish;
    private readonly ID3D11InputLayout _layout;
    private readonly ID3D11Buffer _frame, _object, _post;
    private readonly ID3D11SamplerState _smooth, _clamp, _compare;
    private readonly ID3D11RasterizerState _solid, _biased, _inside, _outside;
    private readonly ID3D11DepthStencilState _depthOn, _depthOff, _depthRead;
    private readonly ID3D11BlendState _blend;
    private readonly ID3D11DepthStencilView _shadowDepth;
    private readonly ID3D11ShaderResourceView _shadowView;

    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _color, _haloA, _haloB, _output;
    private ID3D11Texture2D? _colorTexture, _resolvedTexture;
    private ID3D11DepthStencilView? _depth;
    private ID3D11ShaderResourceView? _resolved, _haloAView, _haloBView;

    [StructLayout(LayoutKind.Sequential)] private struct FrameData { public Matrix4x4 View, Light; public Vector4 Eye, Key, Side, ShakeLeft, ShakeRight; }
    [StructLayout(LayoutKind.Sequential)] private struct ObjectData { public Matrix4x4 World; public Vector4 Albedo, Emissive, Highlight, Glass, Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct PostData { public Vector4 Step, Shadow; }

    public ControllerRenderer(ControllerScene scene)
    {
        _scene = scene;
        const DeviceCreationFlags flags = DeviceCreationFlags.BgraSupport;
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        // Sin tarjeta gráfica compatible se usa el dibujado por procesador de Windows.
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, flags, levels, out _device!, out _context!).Failure)
            D3D11.D3D11CreateDevice(null, DriverType.Warp, flags, levels, out _device!, out _context!).CheckError();

        try
        {
            using var stream = typeof(ControllerRenderer).Assembly.GetManifestResourceStream("Shaders.hlsl")!;
            using var reader = new StreamReader(stream);
            var source = reader.ReadToEnd();
            var sceneCode = Compile(source, "SceneVS", "vs_5_0");
            _sceneVertex = Own(_device.CreateVertexShader(sceneCode.Span));
            _shadowVertex = Own(_device.CreateVertexShader(Compile(source, "ShadowVS", "vs_5_0").Span));
            _screenVertex = Own(_device.CreateVertexShader(Compile(source, "ScreenVS", "vs_5_0").Span));
            _scenePixel = Own(_device.CreatePixelShader(Compile(source, "ScenePS", "ps_5_0").Span));
            _shellSolid = Own(_device.CreatePixelShader(Compile(source, "ShellSolidPS", "ps_5_0").Span));
            _shellDepth = Own(_device.CreatePixelShader(Compile(source, "ShellDepthPS", "ps_5_0").Span));
            _shellClear = Own(_device.CreatePixelShader(Compile(source, "ShellClearPS", "ps_5_0").Span));
            _bright = Own(_device.CreatePixelShader(Compile(source, "BrightPS", "ps_5_0").Span));
            _blur = Own(_device.CreatePixelShader(Compile(source, "BlurPS", "ps_5_0").Span));
            _finish = Own(_device.CreatePixelShader(Compile(source, "FinishPS", "ps_5_0").Span));
            _layout = Own(_device.CreateInputLayout(
            [
                new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0)
            ], sceneCode.Span));

            _frame = ConstantBuffer<FrameData>();
            _object = ConstantBuffer<ObjectData>();
            _post = ConstantBuffer<PostData>();
            _smooth = Sampler(Filter.Anisotropic, 8);
            _clamp = Sampler(Filter.MinMagMipLinear, 1);
            _compare = Sampler(Filter.ComparisonMinMagLinearMipPoint, 1);
            _solid = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
            {
                FrontCounterClockwise = true, MultisampleEnable = true, DepthClipEnable = true
            }));
            _inside = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.Front, FillMode.Solid)
            {
                FrontCounterClockwise = true, MultisampleEnable = true, DepthClipEnable = true
            }));
            _outside = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.Back, FillMode.Solid)
            {
                FrontCounterClockwise = true, MultisampleEnable = true, DepthClipEnable = true
            }));
            _biased = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
            {
                DepthBias = 400, SlopeScaledDepthBias = 2.5f, DepthClipEnable = true
            }));
            _depthOn = Own(_device.CreateDepthStencilState(DepthStencilDescription.Default));
            _depthOff = Own(_device.CreateDepthStencilState(DepthStencilDescription.None));
            _depthRead = Own(_device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.Zero, ComparisonFunction.LessEqual)));
            _blend = Own(_device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha)));

            var shadow = Own(_device.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, ShadowSize, ShadowSize, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource)));
            _shadowDepth = Own(_device.CreateDepthStencilView(shadow, new DepthStencilViewDescription(shadow, DepthStencilViewDimension.Texture2D, Format.D32_Float)));
            _shadowView = Own(_device.CreateShaderResourceView(shadow, new ShaderResourceViewDescription(shadow, ShaderResourceViewDimension.Texture2D, Format.R32_Float)));

            using var factory = D2D1.D2D1CreateFactory<ID2D1Factory>();
            using var text = DWrite.DWriteCreateFactory<IDWriteFactory>();
            var empty = Texture(factory, text, new Drawing(4, 4, _ => { }));
            foreach (var part in scene.Model.Parts)
                _parts.Add((part,
                    Own(_device.CreateBuffer(part.Mesh.Vertices, BindFlags.VertexBuffer)),
                    Own(_device.CreateBuffer(part.Mesh.Indices, BindFlags.IndexBuffer)),
                    part.Surface is null ? empty : Texture(factory, text, part.Surface),
                    part.Glow is null ? empty : Texture(factory, text, part.Glow)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Crea la superficie para la interfaz y devuelve el puntero que hay que asociar al panel.</summary>
    public nint CreateSwapChain(int width, int height)
    {
        using var dxgi = _device.QueryInterface<IDXGIDevice1>();
        dxgi.MaximumFrameLatency = 1;
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        _swapChain = factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, width), Height = (uint)Math.Max(1, height), Format = Format.B8G8R8A8_UNorm, BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Ignore
        });
        return _swapChain.NativePointer;
    }

    /// <summary>Ajusta la superficie a un tamaño en píxeles y a la escala de la pantalla.</summary>
    public void Resize(int width, int height, float scaleX, float scaleY)
    {
        if (_swapChain is null) return;
        ReleaseSized();
        _swapChain.ResizeBuffers(2, (uint)Math.Max(1, width), (uint)Math.Max(1, height), Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
        using var scaled = _swapChain.QueryInterface<IDXGISwapChain2>();
        scaled.MatrixTransform = Matrix3x2.CreateScale(1 / scaleX, 1 / scaleY);
    }

    /// <summary>Dibuja el estado actual y lo muestra.</summary>
    public void Present()
    {
        if (_swapChain is null) return;
        if (_output is null)
        {
            using var buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
            CreateTargets(buffer);
        }
        Draw();
        _swapChain.Present(0, PresentFlags.None).CheckError();
    }

    /// <summary>Dibuja en memoria y devuelve los píxeles BGRA con alfa premultiplicado. Para pruebas y capturas.</summary>
    public byte[] Capture(int width, int height)
    {
        ReleaseSized();
        using var target = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        using var staging = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        CreateTargets(target);
        Draw();
        ReleaseSized();
        _context.CopyResource(staging, target);
        var map = _context.Map(staging, 0, MapMode.Read);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, pixels, y * width * 4, width * 4);
        _context.Unmap(staging, 0);
        return pixels;
    }

    private void CreateTargets(ID3D11Texture2D output)
    {
        var (width, height) = (output.Description.Width, output.Description.Height);
        _output = Size(_device.CreateRenderTargetView(output));
        _colorTexture = Size(_device.CreateTexture2D(new Texture2DDescription(Hdr, width, height, 1, 1, BindFlags.RenderTarget, sampleCount: Samples)));
        _color = Size(_device.CreateRenderTargetView(_colorTexture));
        var depth = Size(_device.CreateTexture2D(new Texture2DDescription(Format.D32_Float, width, height, 1, 1, BindFlags.DepthStencil, sampleCount: Samples)));
        _depth = Size(_device.CreateDepthStencilView(depth));
        (_resolvedTexture, _, _resolved) = Target(width, height);
        (_, _haloA, _haloAView) = Target(Math.Max(1, width / 4), Math.Max(1, height / 4));
        (_, _haloB, _haloBView) = Target(Math.Max(1, width / 4), Math.Max(1, height / 4));

        (ID3D11Texture2D, ID3D11RenderTargetView, ID3D11ShaderResourceView) Target(uint w, uint h)
        {
            var texture = Size(_device.CreateTexture2D(new Texture2DDescription(Hdr, w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource)));
            return (texture, Size(_device.CreateRenderTargetView(texture)), Size(_device.CreateShaderResourceView(texture)));
        }
    }

    private void Draw()
    {
        var (width, height) = (_colorTexture!.Description.Width, _colorTexture.Description.Height);
        var light = Matrix4x4.CreateLookAt(Key * 8, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreateOrthographic(6.4f, 6.4f, 4, 12);
        Update(_frame, new FrameData
        {
            View = _scene.ViewProjection, Light = light, Eye = new Vector4(0, 0, ControllerScene.CameraDistance, 1), Key = new Vector4(Key, 0),
            Side = _scene.SideAxis, ShakeLeft = new Vector4(_scene.ShakeLeft, _scene.Clearness), ShakeRight = new Vector4(_scene.ShakeRight, 0)
        });

        _context.ClearState();
        _context.IASetInputLayout(_layout);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ID3D11Buffer[] constants = [_frame, _object, _post];
        for (uint slot = 0; slot < 3; slot++)
        {
            _context.VSSetConstantBuffer(slot, constants[slot]);
            _context.PSSetConstantBuffer(slot, constants[slot]);
        }
        _context.PSSetSampler(0, _smooth);
        _context.PSSetSampler(1, _compare);
        _context.OMSetDepthStencilState(_depthOn);

        // 1. Profundidad vista desde la luz principal.
        _context.ClearDepthStencilView(_shadowDepth, DepthStencilClearFlags.Depth, 1, 0);
        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!, _shadowDepth);
        _context.RSSetState(_biased);
        _context.RSSetViewport(0, 0, ShadowSize, ShadowSize);
        _context.VSSetShader(_shadowVertex);
        DrawParts(part => part.Motion != Motion.Motor);

        // 2. Mando.
        _context.ClearRenderTargetView(_color!, new Color4(0, 0, 0, 0));
        _context.ClearDepthStencilView(_depth!, DepthStencilClearFlags.Depth, 1, 0);
        _context.OMSetRenderTargets(_color!, _depth);
        _context.RSSetState(_solid);
        _context.RSSetViewport(0, 0, width, height);
        _context.VSSetShader(_sceneVertex);
        _context.PSSetShader(_scenePixel);
        _context.PSSetShaderResource(2, _shadowView);
        if (_scene.Clearness <= 0) DrawParts(part => part.Motion != Motion.Motor);
        else DrawTranslucent();
        _context.ResolveSubresource(_resolvedTexture!, 0, _colorTexture, 0, Hdr);

        // 3. Halo de las luces y revelado final.
        _context.IASetInputLayout(null);
        _context.VSSetShader(_screenVertex);
        _context.OMSetDepthStencilState(_depthOff);
        _context.PSSetSampler(0, _clamp);
        var (w, h) = (Math.Max(1, width / 4), Math.Max(1, height / 4));
        // El desenfoque crece con el mando para que el halo se vea igual a cualquier tamaño.
        var spread = Math.Clamp(_scene.PixelsPerUnit * width / _scene.Width / 4 * .022f, .4f, 4);
        Pass(_bright, _haloA!, _resolved!, null, w, h, new Vector4(1f / width, 1f / height, 0, 0));
        Pass(_blur, _haloB!, _haloAView!, null, w, h, new Vector4(spread / w, 0, 0, 0));
        Pass(_blur, _haloA!, _haloBView!, null, w, h, new Vector4(0, spread / h, 0, 0));
        Pass(_finish, _output!, _resolved!, _haloAView, width, height, Vector4.Zero);
    }

    /// <summary>
    /// Empuñaduras translúcidas. Lo opaco va primero; después, las caras interiores de la carcasa y por último la
    /// superficie exterior más cercana. Así el resultado no depende del orden de los triángulos al girar.
    /// </summary>
    private void DrawTranslucent()
    {
        DrawParts(part => !part.Shell);
        _context.PSSetShader(_shellSolid);
        DrawParts(part => part.Shell);

        _context.OMSetBlendState(_blend);
        _context.OMSetDepthStencilState(_depthRead);
        _context.RSSetState(_inside);
        _context.PSSetShader(_shellClear);
        DrawParts(part => part.Shell);

        _context.RSSetState(_outside);
        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!, _depth);
        _context.OMSetDepthStencilState(_depthOn);
        _context.PSSetShader(_shellDepth);
        DrawParts(part => part.Shell);

        _context.OMSetRenderTargets(_color!, _depth);
        _context.OMSetDepthStencilState(_depthRead);
        _context.PSSetShader(_shellClear);
        DrawParts(part => part.Shell);
        _context.OMSetBlendState(null);
        _context.RSSetState(_solid);
    }

    private void DrawParts(Func<Part, bool> include)
    {
        foreach (var (part, vertices, indices, surface, glow) in _parts)
        {
            if (!include(part)) continue;
            var light = _scene.LightOf(part);
            Update(_object, new ObjectData
            {
                World = _scene.WorldOf(part),
                Albedo = new Vector4(part.Color.Linear(), (float)Math.Clamp(.78 - part.Gloss * .62, .16, .9)),
                Emissive = new Vector4((part.Emissive?.Linear() ?? Vector3.Zero) * 2.4f * light, part.Glow is null ? 0 : 2.4f * light),
                Highlight = new Vector4(_scene.HighlightOf(part) * .62f, part.Surface is null ? 0 : 1),
                Glass = part.Glass is { } glass ? new Vector4((float)glass.Radius, (float)glass.Bottom, (float)glass.Top, light) : Vector4.Zero,
                Extra = new Vector4(part.Motion == Motion.Motor ? 1 : 0, part.Metal ? 1 : 0, 0, 0)
            });
            _context.PSSetShaderResource(0, surface);
            _context.PSSetShaderResource(1, glow);
            _context.IASetVertexBuffer(0, vertices, (uint)Unsafe.SizeOf<Vertex>());
            _context.IASetIndexBuffer(indices, Format.R32_UInt, 0);
            _context.DrawIndexed((uint)part.Mesh.Indices.Length, 0, 0);
        }
    }

    private void Pass(ID3D11PixelShader shader, ID3D11RenderTargetView target, ID3D11ShaderResourceView source, ID3D11ShaderResourceView? extra, uint width, uint height, Vector4 step)
    {
        var unit = _scene.PixelsPerUnit;
        Update(_post, new PostData
        {
            Step = step, Shadow = new Vector4(.5f, .5f + unit * 1.85f / _scene.Height, unit * 2.3f / _scene.Width, unit * .34f / _scene.Height)
        });
        // Una textura no puede leerse y escribirse a la vez: primero se suelta la anterior.
        _context.PSUnsetShaderResource(0);
        _context.PSUnsetShaderResource(1);
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(0, 0, width, height);
        _context.PSSetShader(shader);
        _context.PSSetShaderResource(0, source);
        if (extra is not null) _context.PSSetShaderResource(1, extra);
        _context.Draw(3, 0);
    }

    private ID3D11ShaderResourceView Texture(ID2D1Factory factory, IDWriteFactory text, Drawing drawing)
    {
        if (_textures.TryGetValue(drawing, out var ready)) return ready;
        var (width, height) = ((uint)drawing.Width, (uint)drawing.Height);
        using var canvas = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, width, height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using (var surface = canvas.QueryInterface<IDXGISurface>())
        using (var target = factory.CreateDxgiSurfaceRenderTarget(surface, new RenderTargetProperties(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)) { DpiX = 96, DpiY = 96 }))
        using (var painter = new Painter(factory, text, target))
        {
            target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            target.BeginDraw();
            target.Clear(new Color4(0, 0, 0, 0));
            drawing.Paint(painter);
            target.EndDraw().CheckError();
        }

        var texture = Own(_device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, width, height, 1, 0,
            BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.GenerateMips)));
        _context.CopySubresourceRegion(texture, 0, 0, 0, 0, canvas, 0);
        var view = Own(_device.CreateShaderResourceView(texture));
        _context.GenerateMips(view);
        return _textures[drawing] = view;
    }

    private static ReadOnlyMemory<byte> Compile(string source, string entry, string profile) =>
        Compiler.Compile(source, entry, "Shaders.hlsl", profile, ShaderFlags.OptimizationLevel3);

    private ID3D11SamplerState Sampler(Filter filter, uint anisotropy) => Own(_device.CreateSamplerState(new SamplerDescription(
        filter, TextureAddressMode.Clamp, 0, anisotropy, ComparisonFunction.LessEqual, 0, float.MaxValue)));

    private ID3D11Buffer ConstantBuffer<T>() where T : unmanaged =>
        Own(_device.CreateBuffer((uint)Unsafe.SizeOf<T>(), BindFlags.ConstantBuffer));

    private void Update<T>(ID3D11Buffer buffer, T data) where T : unmanaged => _context.UpdateSubresource(in data, buffer);

    private T Own<T>(T resource) where T : IDisposable { _owned.Add(resource); return resource; }
    private T Size<T>(T resource) where T : IDisposable { _sized.Add(resource); return resource; }

    private void ReleaseSized()
    {
        _context.ClearState();
        for (var i = _sized.Count - 1; i >= 0; i--) _sized[i].Dispose();
        _sized.Clear();
        _output = null;
        _context.Flush();
    }

    public void Dispose()
    {
        ReleaseSized();
        _swapChain?.Dispose();
        _swapChain = null;
        for (var i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
        _owned.Clear();
        _context.Dispose();
        _device.Dispose();
    }
}
