using Sia.Engine.Lighting;
using Sia.Engine.Mesh;
using Sia.Engine.Rendering.Pbr;
using Sia.Engine.Rendering;
using Sia.GLFW;
using Sia.Input;
using Sia.Math;
using Sia;

namespace Sia.Engine.Example;

internal sealed partial class SceneExampleApp
{
    private const float PbrPixelError = .125f;
    private Aabb _inspectionBounds;
    private Aabb _inspectionSceneBounds;
    private float _inspectionDistance;
    private float _inspectionTourPhase;
    private bool _inspectionTour;
#if !BROWSER
    private uint _inspectionKeys;
#endif
    private (int Distance, bool Touring, VisibilityDebugMode Mode, uint Triangles)? _inspectionStatus;

    private void InitializePbrRendering()
    {
        PrepareInspectionBounds();
        InitializeMaterialRendering();
        _renderPipeline = new RenderFeaturePipelineBuilder<RenderFrameContext>().Add(_sceneRenderer!).Build();
        Console.WriteLine($"PBR: {_materialInstanceCount} section instances; {_options.Quality}; pre-cooked selected geometry.");
    }

    private void PrepareInspectionBounds()
    {
        _inspectionBounds = new(new float3(float.PositiveInfinity), new float3(float.NegativeInfinity));
        void Include(Aabb bounds) => _inspectionBounds = new(math.min(_inspectionBounds.Min, bounds.Min), math.max(_inspectionBounds.Max, bounds.Max));
        if (_rasterScene is { } raster) {
            foreach (var geometry in raster.Geometry.Span) Include(geometry.Bounds);
        }
        else if (_materialStream is { } scene) {
            Include(scene.GeometryBounds);
        }
        else throw new InvalidOperationException("PBR requires an acquired Raster or Virtual scene.");
        _inspectionSceneBounds = _materialBounds;
    }

    private unsafe void InitializeInspectionControls()
    {
#if !BROWSER
        GlfwUnsafe.SetKeyCallback((WindowHandle*)_window.Handle, (_, key, _, action, _) => {
            if (action == InputAction.Press) {
                _inspectionKeys |= key switch {
                    Key.Space => 1u,
                    Key.M => 2u,
                    Key.R => 4u,
                    Key.S or Key.Down => 8u,
                    Key.W or Key.Up => 16u,
                    _ => 0u
                };
            }
        });
        Console.WriteLine(_authoredCamera is null
            ? "W/S or Up/Down: near/far. Space: pause/resume tour. M: triangles/shaded. R: return near."
            : "Authored camera. M: triangles/shaded.");
#endif
    }

    private void UpdateInspection(float deltaTime)
    {
#if BROWSER
        var pressed = (uint)_browserCommands;
        if (_authoredCamera is null && (pressed & 256) != 0) {
            var distance = _browserDistance;
            if (double.IsFinite(distance)) {
                _inspectionDistance = (float)System.Math.Clamp(distance, 0, 1);
                _inspectionTour = false;
            }
        }
#else
        bool Down(Key key) => Glfw.GetKey(_window, key) != InputAction.Release;
        var pressed = _inspectionKeys;
        _inspectionKeys = 0;
#endif
        if ((pressed & 2) != 0) {
            _sceneRenderer!.DebugMode = _sceneRenderer.DebugMode == VisibilityDebugMode.Triangles
                ? VisibilityDebugMode.Shaded : VisibilityDebugMode.Triangles;
        }
        if (_authoredCamera is not null) {
            PublishInspectionStatus();
            return;
        }
        if ((pressed & 1) != 0) {
            _inspectionTour = !_inspectionTour;
            _inspectionTourPhase = MathF.Acos(1 - 2 * _inspectionDistance);
        }
        if ((pressed & 4) != 0) {
            _inspectionDistance = 0;
            _inspectionTour = false;
        }
#if !BROWSER
        {
            var direction = (Down(Key.S) || Down(Key.Down) ? 1 : 0) - (Down(Key.W) || Down(Key.Up) ? 1 : 0);
            var step = ((pressed & 8) != 0 ? 1 : 0) - ((pressed & 16) != 0 ? 1 : 0);
            if (direction != 0 || step != 0) {
                _inspectionTour = false;
                _inspectionDistance = System.Math.Clamp(_inspectionDistance + direction * deltaTime * 0.25f + step * 0.01f, 0, 1);
            }
        }
#endif
        if (_inspectionTour) {
            _inspectionTourPhase = (_inspectionTourPhase + deltaTime * (MathF.Tau / 36)) % MathF.Tau;
            _inspectionDistance = (1 - MathF.Cos(_inspectionTourPhase)) * 0.5f;
        }
        PublishInspectionStatus();
    }

    private void PublishInspectionStatus()
    {
        var triangles = _sceneRenderer!.FrameStatistics.Triangles;
        var status = ((int)(_inspectionDistance * 100), _inspectionTour, _sceneRenderer!.DebugMode, triangles);
        if (_inspectionStatus != status) {
            _inspectionStatus = status;
            var scene = $"{_materialInstanceCount} instances | {_options.Quality} | {triangles:N0} triangles";
            var camera = _authoredCamera is { } source ? $"Camera {source.Id:N}"
                : $"Near 0 -- {(int)(_inspectionDistance * 100)} -- 100 Far | {(_inspectionTour ? "Tour" : "Paused")}";
            Glfw.SetTitle(_window, $"Sia.Engine - {scene} | {_sceneRenderer.DebugMode} | {camera}");
#if BROWSER
            _browserInspection = (_inspectionDistance, _inspectionTour, _sceneRenderer.DebugMode == VisibilityDebugMode.Triangles,
                _authoredCamera is null ? scene : $"{scene} | {camera}");
#endif
        }
    }

    private float3 InspectionEye(float aspect, float3 target)
    {
        var half = (_inspectionBounds.Max - _inspectionBounds.Min) * 0.5f;
        var radius = System.Math.Max(0.001f, System.Math.Max(half.y, half.x / aspect));
        var near = half.z + radius * 1.05f / MathF.Tan(MathF.PI / 6);
        var wallHalf = (_inspectionSceneBounds.Max - _inspectionSceneBounds.Min) * 0.5f;
        var far = half.z + System.Math.Max(wallHalf.y, wallHalf.x / aspect) * 1.3f / MathF.Tan(MathF.PI / 6);
        return target + new float3(0, 0, near * MathF.Pow(far / near, _inspectionDistance));
    }

    private PbrSceneStream? _materialStream;
    private bool _pagedRasterStreaming;
    private PbrRasterScene? _rasterScene;
    private PbrBvhScene? _traceScene;
    private int _materialInstanceCount;
    private PbrSceneFiles.Prepared? _referenceScene;
    private PbrSceneData? _sceneLighting;
    private Entity _assetRoot;
    private Aabb _materialBounds;

    private void AcquireReferenceScene()
    {
        if (_referenceScene is not { } prepared) return;
        switch (prepared) {
            case PbrSceneFiles.PreparedRasterStreaming raster: {
                var acquired = PbrSceneFiles.AcquireRasterStreaming(_renderWorld!.Entities, raster);
                _assetRoot = acquired.Root; _materialStream = acquired.Stream;
                _rasterScene = acquired.Stream is null ? acquired.Scene : null;
                _materialInstanceCount = acquired.Scene.Instances.Length;
                break;
            }
            case PbrSceneFiles.PreparedMixed mixed: {
                var acquired = PbrSceneFiles.AcquireMixed(_renderWorld!.Entities, mixed);
                _assetRoot = acquired.Root; _materialStream = acquired.Stream; _traceScene = acquired.Trace;
                _pagedRasterStreaming = mixed.RasterPages.Count != 0;
                _materialInstanceCount = acquired.Stream.SourceInstanceCount;
                break;
            }
            case PbrSceneFiles.Prepared<MeshRasterRecord> raster: {
                var acquired = PbrSceneFiles.AcquireRaster(_renderWorld!.Entities, raster);
                _assetRoot = acquired.Root; _rasterScene = acquired.Scene;
                _materialInstanceCount = acquired.Scene.Instances.Length;
                break;
            }
            default: throw new InvalidOperationException("Unsupported prepared scene product.");
        }
        AcquireLightmapAssets(prepared.Scene.Data);
        _sceneLighting = prepared.Scene.Data;
        _referenceScene = null;
        Console.WriteLine(prepared.Scene.Data.Attribution);
        Console.WriteLine($"Reference PBR scene: {prepared.Scene.Data.Instances.Length} Mesh instances; {_materialInstanceCount} section instances.");
    }

    private void BuildMaterialScene()
    {
        if (_materialStream is null && _rasterScene is null) throw new InvalidOperationException("A PBR scene input is required.");
        var world = _sceneWorld!;
        _materialBounds = new(new float3(float.PositiveInfinity), new float3(float.NegativeInfinity));
        if (_rasterScene is { } raster) _materialBounds = raster.Bounds;
        else _materialBounds = _materialStream!.Bounds;
        var shadows = world.AcquireAddon<ShadowAtlasConfig>();
        shadows.TileResolution = _qualitySettings.ShadowResolution;
        shadows.CascadeCount = 3;
        shadows.ShadowDistance = 30;
        shadows.DirectionalFarCascadeDistance = _options.DirectionalFarCascadeDistance;
        LightingFiles.PublishSceneLights(world, _sceneLighting, _bakedEnvironment?.Sky ?? _lightmapInput?.Set.BakeSettings.Sky);
        _sceneLighting = null;
    }

    private void InitializeMaterialRendering()
    {
        var frame = new GpuFrame(_sceneWorld!, _renderWorld!.Entities, _renderDevice, _renderQueue);
        var preset = _qualitySettings;
        var settings = preset with {
            ExposureCompensation = _options.ExposureCompensation,
            AutoExposure = _options.AutoExposure ? new PbrAutoExposureSettings() : null,
            BakedEnvironment = _bakedEnvironment,
            BakedProbes = _bakedProbes,
            DisplayTransform = _displayTransform,
            ReflectionCaptures = _captureInputs ?? [],
            Lightmaps = _lightmapInput,
            TraceScene = _traceScene,
            TargetPixelError = _options.Quality == RenderQuality.Low ? preset.TargetPixelError : PbrPixelError,
            ShadowTexelError = _options.Quality == RenderQuality.Low ? preset.ShadowTexelError : PbrPixelError,
            Streaming = _pagedRasterStreaming ? preset.Streaming with {
                GpuTraversal = _options.Quality != RenderQuality.Low && preset.Streaming.GpuTraversal,
                DecodedBytes = 32L * 1024 * 1024,
                MaximumSelectionNodesPerView = _options.Quality == RenderQuality.Low ? 0 : preset.Streaming.MaximumSelectionNodesPerView
            } : preset.Streaming,
        };
        _sceneRenderer = _rasterScene is { } raster ? new PbrRenderer(in frame, raster, _surfaceFormat, settings)
            : new PbrRenderer(in frame, _materialStream!, _surfaceFormat, settings);
        InitializeInspectionControls();
        Console.WriteLine($"PBR workflow: {_options.Quality}; {settings.OpaquePath}; pixel error {settings.TargetPixelError}; shadow texel error {settings.ShadowTexelError}; shadow size {settings.ShadowResolution}; environment {(settings.BakedEnvironment is null ? "procedural" : "baked")}. Independent selected geometry.");
        Console.WriteLine($"Static reflection regions: {settings.ReflectionCaptures.Length}.");
        Console.WriteLine($"Live reflections: {settings.Reflections is not null}.");
        var diffuse = settings.BakedProbes is { } probes ? $"{probes.Count} baked probes"
            : settings.DynamicSceneGi ? $"dynamic probes, {settings.ProbeUpdates} updates, {settings.Lightmaps?.Set.BakeSettings.Samples ?? (int)settings.ProbeSamples} samples"
            : "environment";
        Console.WriteLine($"Scene diffuse GI: {diffuse}, lightmaps {settings.Lightmaps is not null}, signed correction {settings.DynamicSceneGi && settings.Lightmaps is not null}.");
        _materialStream = null;
        _rasterScene = null;
        _traceScene = null;
        _lightmapInput = null;
    }

    public async ValueTask StopSceneStreamingAsync()
    {
        if (_shutdownComplete) return;
        // Capture on the graphics owner, including the Unlit path without a PBR renderer.
        var completion = _queue.IsNull ? Task.FromResult(true) : GpuQueueCompletion.AfterSubmittedWork(_queue);
        if (_sceneRenderer is { } renderer) await renderer.StopStreamingAsync().ConfigureAwait(false);
        if (!await completion.ConfigureAwait(false))
            throw new InvalidOperationException("Scene GPU queue shutdown failed; graphics resources remain retained.");
        _shutdownComplete = true;
    }

    private LightingFiles.Prepared? _preparedLighting;
    private IblEnvironmentAsset? _bakedEnvironment;
    private DiffuseProbeAsset? _bakedProbes;
    private DisplayTransformData? _displayTransform;
    private LightmapFiles.Prepared? _preparedLightmaps;
    private PbrLightmapInput? _lightmapInput;
    private ReflectionCaptureFiles.Prepared[]? _preparedCaptures;
    private PbrReflectionCaptureInput[]? _captureInputs;
    private readonly List<Sia.Entity> _captureRoots = [];

    private void AcquireCaptureAssets()
    {
        if (_preparedCaptures is not { Length: > 0 } prepared) { _preparedCaptures = null; return; }
        var inputs = new PbrReflectionCaptureInput[prepared.Length];
        for (var at = 0; at < prepared.Length; at++) {
            var acquired = ReflectionCaptureFiles.Acquire(_renderWorld!.Entities, prepared[at]);
            _captureRoots.Add(acquired.Root); inputs[at] = acquired.Input;
        }
        _captureInputs = inputs; _preparedCaptures = null;
    }

    private void AcquireLightmapAssets(PbrSceneData scene)
    {
        if (_preparedLightmaps is not { } prepared) return;
        _lightmapInput = LightmapFiles.CreateInput(_renderWorld!.Entities, prepared, scene, _assetRoot);
        _preparedLightmaps = null;
    }

    private void AcquireLightingAssets()
    {
        if (_preparedLighting is not { } prepared) return;
        var world = _renderWorld!.Entities;
        var identity = _materialStream?.Identity ?? _rasterScene?.TransportIdentity
            ?? throw new InvalidOperationException("Lighting requires an acquired scene.");
        var probes = LightingFiles.AcquireBakedProbes(world, prepared, _assetRoot, identity.Span);
        _bakedProbes = probes.IsValid ? probes.Get<DiffuseProbeResource>().Data : null;
        var acquired = LightingFiles.Acquire(world, prepared, _assetRoot);
        _bakedEnvironment = acquired.IsValid ? acquired.Get<IblEnvironmentResource>().Data : null;
        var display = LightingFiles.AcquireDisplayTransform(world, prepared, _assetRoot);
        _displayTransform = display.IsValid ? display.Get<DisplayTransformResource>().Data : null;
        _preparedLighting = null;
    }
}
