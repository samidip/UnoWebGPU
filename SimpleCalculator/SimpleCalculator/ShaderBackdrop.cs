using System.Diagnostics;
using Silk.NET.Core.Native;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using Buffer = Silk.NET.WebGPU.Buffer;

namespace SimpleCalculator;

/// <summary>
/// An animated aurora gradient drawn with a WGSL shader through WebGPU.
/// Renders nothing when the app isn't running on the WebGPU backend, letting the page background show through.
/// </summary>
public sealed unsafe partial class ShaderBackdrop : WebGpuCanvasElement
{
    private const string Shader = """
        struct Uniforms {
            time: f32,
            dark: f32,
            resolution: vec2f,
        };

        @group(0) @binding(0) var<uniform> u: Uniforms;

        @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
            // One triangle that covers the whole target
            var corners = array<vec2f, 3>(vec2f(-1.0, -3.0), vec2f(-1.0, 1.0), vec2f(3.0, 1.0));
            return vec4f(corners[i], 0.0, 1.0);
        }

        fn blob(p: vec2f, center: vec2f, radius: f32) -> f32 {
            let d = length(p - center);
            return exp(-(d * d) / (radius * radius));
        }

        fn hash(p: vec2f) -> f32 {
            return fract(sin(dot(p, vec2f(12.9898, 78.233))) * 43758.5453);
        }

        @fragment fn fs(@builtin(position) position: vec4f) -> @location(0) vec4f {
            let t = u.time * 0.25;
            var p = (position.xy - 0.5 * u.resolution) / min(u.resolution.x, u.resolution.y);

            // Gentle domain warp so the blobs flow like an aurora
            p += 0.08 * vec2f(sin(p.y * 3.0 + t * 1.7), cos(p.x * 3.0 + t * 1.3));

            let b1 = blob(p, vec2f(sin(t) * 0.45, cos(t * 0.8) * 0.35 - 0.2), 0.55);
            let b2 = blob(p, vec2f(cos(t * 0.7) * 0.5, sin(t * 1.1) * 0.4 + 0.25), 0.5);
            let b3 = blob(p, vec2f(sin(t * 1.3 + 2.0) * 0.4, cos(t * 0.6 + 1.0) * 0.5), 0.45);

            let base = mix(vec3f(0.96, 0.94, 0.99), vec3f(0.06, 0.05, 0.10), u.dark);
            let violet = mix(vec3f(0.72, 0.62, 1.00), vec3f(0.36, 0.22, 0.78), u.dark);
            let coral = mix(vec3f(1.00, 0.74, 0.64), vec3f(0.72, 0.24, 0.46), u.dark);
            let teal = mix(vec3f(0.52, 0.86, 0.86), vec3f(0.08, 0.46, 0.56), u.dark);

            var color = base;
            color = mix(color, violet, b1 * 0.85);
            color = mix(color, coral, b2 * 0.75);
            color = mix(color, teal, b3 * 0.70);

            // Soft vignette and a touch of grain to avoid banding
            let uv = position.xy / u.resolution;
            color *= mix(1.0, 0.82, u.dark * smoothstep(0.35, 0.95, length(uv - 0.5) * 1.4));
            color += (hash(position.xy + fract(u.time)) - 0.5) * 0.02;

            return vec4f(color, 1.0);
        }
        """;

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark),
        typeof(bool),
        typeof(ShaderBackdrop),
        new PropertyMetadata(false, (d, e) => ((ShaderBackdrop)d)._isDark = (bool)e.NewValue));

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private RenderPipeline* _pipeline;
    private BindGroupLayout* _bindGroupLayout;
    private Buffer* _uniformBuffer;
    private BindGroup* _bindGroup;

    // Cached for the render thread, which can't read dependency properties
    private volatile bool _isDark;

    public bool IsDark
    {
        get => (bool)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    private struct Uniforms
    {
        public float Time;
        public float Dark;
        public float Width;
        public float Height;
    }

    protected override void Init(WebGpuCanvasContext context)
    {
        var wgpu = context.Api;
        var code = (byte*)SilkMarshal.StringToPtr(Shader);
        var vs = (byte*)SilkMarshal.StringToPtr("vs");
        var fs = (byte*)SilkMarshal.StringToPtr("fs");

        var wgsl = new ShaderModuleWGSLDescriptor { Chain = new ChainedStruct { SType = SType.ShaderModuleWgslDescriptor }, Code = code };
        var moduleDescriptor = new ShaderModuleDescriptor { NextInChain = &wgsl.Chain };
        var module = wgpu.DeviceCreateShaderModule(context.Device, &moduleDescriptor);

        var target = new ColorTargetState { Format = context.TargetFormat, WriteMask = ColorWriteMask.All };
        var fragment = new FragmentState { Module = module, EntryPoint = fs, TargetCount = 1, Targets = &target };
        var pipelineDescriptor = new RenderPipelineDescriptor
        {
            Vertex = new VertexState { Module = module, EntryPoint = vs },
            Fragment = &fragment,
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
            Multisample = new MultisampleState { Count = 1, Mask = uint.MaxValue },
        };
        _pipeline = wgpu.DeviceCreateRenderPipeline(context.Device, &pipelineDescriptor);

        wgpu.ShaderModuleRelease(module);
        SilkMarshal.Free((nint)code);
        SilkMarshal.Free((nint)vs);
        SilkMarshal.Free((nint)fs);

        var bufferDescriptor = new BufferDescriptor
        {
            Usage = BufferUsage.Uniform | BufferUsage.CopyDst,
            Size = (ulong)sizeof(Uniforms),
        };
        _uniformBuffer = wgpu.DeviceCreateBuffer(context.Device, &bufferDescriptor);

        // The pipeline uses an automatic layout, so take the bind group layout from it
        _bindGroupLayout = wgpu.RenderPipelineGetBindGroupLayout(_pipeline, 0);
        var entry = new BindGroupEntry { Binding = 0, Buffer = _uniformBuffer, Offset = 0, Size = (ulong)sizeof(Uniforms) };
        var bindGroupDescriptor = new BindGroupDescriptor { Layout = _bindGroupLayout, EntryCount = 1, Entries = &entry };
        _bindGroup = wgpu.DeviceCreateBindGroup(context.Device, &bindGroupDescriptor);
    }

    protected override void OnDestroy(WebGpuCanvasContext context)
    {
        var wgpu = context.Api;
        wgpu.BindGroupRelease(_bindGroup);
        wgpu.BindGroupLayoutRelease(_bindGroupLayout);
        wgpu.BufferRelease(_uniformBuffer);
        wgpu.RenderPipelineRelease(_pipeline);
        _bindGroup = null;
        _bindGroupLayout = null;
        _uniformBuffer = null;
        _pipeline = null;
    }

    protected override void RenderOverride(WebGpuCanvasContext context)
    {
        var wgpu = context.Api;

        var uniforms = new Uniforms
        {
            Time = (float)Clock.Elapsed.TotalSeconds,
            Dark = _isDark ? 1f : 0f,
            Width = context.PixelWidth,
            Height = context.PixelHeight,
        };
        wgpu.QueueWriteBuffer(context.Queue, _uniformBuffer, 0, &uniforms, (nuint)sizeof(Uniforms));

        var encoder = wgpu.DeviceCreateCommandEncoder(context.Device, null);
        var attachment = new RenderPassColorAttachment
        {
            View = context.TargetView,
            DepthSlice = uint.MaxValue, // the target is a 2D texture
            LoadOp = LoadOp.Clear,
            StoreOp = StoreOp.Store,
            ClearValue = new Color(0, 0, 0, 1),
        };
        var passDescriptor = new RenderPassDescriptor { ColorAttachmentCount = 1, ColorAttachments = &attachment };
        var pass = wgpu.CommandEncoderBeginRenderPass(encoder, &passDescriptor);
        wgpu.RenderPassEncoderSetPipeline(pass, _pipeline);
        wgpu.RenderPassEncoderSetBindGroup(pass, 0, _bindGroup, 0, null);
        wgpu.RenderPassEncoderDraw(pass, 3, 1, 0, 0);
        wgpu.RenderPassEncoderEnd(pass);
        wgpu.RenderPassEncoderRelease(pass);

        var commands = wgpu.CommandEncoderFinish(encoder, null);
        wgpu.QueueSubmit(context.Queue, 1, &commands);
        wgpu.CommandBufferRelease(commands);
        wgpu.CommandEncoderRelease(encoder);

        // Request the next frame to keep the aurora moving
        Invalidate();
    }
}
