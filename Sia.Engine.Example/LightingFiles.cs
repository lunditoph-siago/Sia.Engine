using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Sia;
using Sia.Asset;
using Sia.Engine.Rendering;
using Sia.Engine.Rendering.Pbr;
using Sia.Engine.Lighting;
using Sia.Math;
using Sia.Reactors;

namespace Sia.Engine.Example;

// Application IO and acquisition composition; Rendering owns the record/value codecs.
internal static partial class LightingFiles
{
    // Scene policy stays in the application. The World owns successfully published lights.
    internal static Entity[] PublishSceneLights(World world, PbrSceneData? scene, ProceduralSky? sky)
    {
        ArgumentNullException.ThrowIfNull(world);
        var authored = scene is { HasAuthoredLights: true };
        var lights = authored ? scene!.Lights : default;
        var shadowedPoints = PbrSceneCatalog.RequiredPointShadowCapacity(lights);
        var environment = sky ?? new ProceduralSky { Intensity = authored ? 0 : .75f };
        var entities = new Entity[authored ? lights.Length : 4]; var count = 0;
        try {
            if (authored) foreach (var light in lights) {
                var rotation = quaternion.identity;
                if (light.Kind != PbrSceneLightKind.Point) {
                    var ray = math.normalize(light.Direction);
                    rotation = quaternion.LookRotation(-ray, MathF.Abs(ray.y) < .999f ? new float3(0, 1, 0) : new float3(1, 0, 0));
                }
                var color = new LightColor(light.Color, light.Intensity);
                var transform = new GlobalTransform(new AffineTransform(light.Position, rotation));
                entities[count++] = light.Kind switch {
                    PbrSceneLightKind.Directional => Create(new DirectionalLight(), color, transform, light.CastShadows),
                    PbrSceneLightKind.Point => Create(new PointLight(light.Range), color, transform, light.CastShadows),
                    PbrSceneLightKind.Spot => Create(new SpotLight(light.Range, light.InnerAngle, light.OuterAngle), color, transform, light.CastShadows),
                    _ => throw new ArgumentException("Unsupported authored light kind.")
                };
            }
            else {
                var sun = quaternion.LookRotation(math.normalize(new float3(-.8f, 1, .4f)), new(0, 1, 0));
                entities[count++] = Create(new DirectionalLight(), new(new(1, .96f, .9f), 3), new(new AffineTransform(float3.zero, sun)), true);
                entities[count++] = Point(new(3, 4, -4), 40);
                entities[count++] = Point(new(5, 4, -8), 24);
                var spot = quaternion.LookRotation(math.normalize(new float3(0, 1, -.3f)), new(0, 0, 1));
                entities[count++] = Create(new SpotLight(12, .3f, .6f), new(new(1, .9f, .75f), 18), new(new AffineTransform(new(2, 6, -5), spot)), true);
            }
            // Capacity is fixed before any PBR view is created; no unused cube
            // layers are allocated for the existing non-point-shadow scenes.
            world.AcquireAddon<ShadowAtlasConfig>().MaxShadowedPointLights = shadowedPoints;
            world.AcquireAddon<EnvironmentLighting>().Sky = environment;
            return entities;
        }
        catch {
            for (var i = count - 1; i >= 0; i--) if (entities[i].IsValid) entities[i].Destroy();
            throw;
        }

        Entity Create<T>(T light, LightColor color, GlobalTransform transform, bool shadow) where T : struct
            => shadow ? world.Create(HList.From(light, new ShadowCaster(), color, transform))
                : world.Create(HList.From(light, color, transform));
        Entity Point(float3 position, float intensity) => world.Create(HList.From(new PointLight(15),
            new LightColor(new(1, .85f, .65f), intensity), new Transform(position, quaternion.identity, new float3(1)),
            GlobalTransform.Identity, new Node<SceneGraph>(null)));
    }

    internal sealed record Prepared(IblEnvironmentRecord? Environment)
    {
        internal AssetContent<IblEnvironmentRecord>? EnvironmentContent { get; init; }
        internal DisplayTransformRecord? DisplayTransform { get; init; }
        internal DiffuseProbeRecord? BakedProbes { get; init; }
    }

    internal static async Task<Prepared> PrepareAsync(string? environment, HttpClient http,
        CancellationToken cancellationToken = default, string? displayTransform = null, string? bakedProbes = null)
    {
        ArgumentNullException.ThrowIfNull(http); cancellationToken.ThrowIfCancellationRequested();
        var sky = await ReadAsync<IblEnvironmentRecord>(environment, http,
            IblEnvironmentAsset.EncodedBytes, cancellationToken, exact: true);
        var display = await ReadAsync<DisplayTransformRecord>(displayTransform, http,
            checked((int)DisplayTransformData.MaximumEncodedBytes), cancellationToken);
        var probes = await ReadAsync<DiffuseProbeRecord>(bakedProbes, http,
            DiffuseProbeAsset.MaximumEncodedBytes, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(sky) { DisplayTransform = display, BakedProbes = probes };
    }

    private static async Task<T?> ReadAsync<T>(string? path, HttpClient http, int size,
        CancellationToken cancellationToken, bool exact = false)
        where T : class, ILoadable<T>
    {
        if (path is null) return null;
        using var input = await AssetInput.OpenAsync(path, http, cancellationToken);
        ReadOnlyMemory<byte> bytes = exact
            ? await AssetInput.ReadExactAsync(input, size, cancellationToken)
            : await AssetInput.ReadBoundedAsync(input, size, cancellationToken);
        if (!MemoryMarshal.TryGetArray(bytes, out var segment))
            throw new InvalidOperationException("Asset input must return an array-backed payload.");
        T Decode(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); cancellationToken.ThrowIfCancellationRequested();
            using var payload = new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false);
            return T.Load(payload, path);
        }
#if BROWSER
        return await Program.BrowserOwner.RunCpuAsync(Decode, cancellationToken);
#else
        return Decode(cancellationToken);
#endif
    }

    private static void RequireOwner(World world, Prepared prepared, Entity owner)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(prepared);
        if (!owner.IsValid || !ReferenceEquals(owner.Host.World, world)
            || Unsafe.IsNullRef(ref owner.GetOrNullRef<AssetMetadata>()))
            throw new ArgumentException("Lighting owner must be an asset entity in the target World.", nameof(owner));
        _ = world.GetAddon<AssetLibrary>();
    }

    internal static Entity AcquireDisplayTransform(World world, Prepared prepared, Entity owner)
    {
        RequireOwner(world, prepared, owner);
        AssetLibrary.RegisterAsset<DisplayTransformResource, DisplayTransformRecord>();
        return prepared.DisplayTransform is { } display ? world.AcquireAsset(display, owner) : default;
    }

    internal static Entity AcquireBakedProbes(World world, Prepared prepared, Entity owner,
        ReadOnlySpan<byte> transportIdentity)
    {
        RequireOwner(world, prepared, owner);
        if (prepared.BakedProbes is not { } probes) return default;
        if (!probes.Data.SceneIdentity.Span.SequenceEqual(transportIdentity))
            throw new InvalidAssetException("Baked probes belong to different scene geometry/materials.");
        AssetLibrary.RegisterAsset<DiffuseProbeResource, DiffuseProbeRecord>();
        return world.AcquireAsset(probes, owner);
    }

    // Synchronous owner-context operation. The caller retains this root until renderers are disposed
    // and destroys it on partial initialization failure. Shared assets keep their existing lifetimes.
    internal static Entity Acquire(World world, Prepared prepared, Entity owner)
    {
        RequireOwner(world, prepared, owner);
        AssetLibrary.RegisterAsset<IblEnvironmentResource, IblEnvironmentRecord>();
        Entity environment = default;
        if (prepared.EnvironmentContent is { } content) {
            var record = prepared.Environment ?? throw new InvalidAssetException("Declared environment has no prepared record.");
            if (record.Data.Write(Stream.Null) != content.Chunks[0].Id)
                throw new InvalidAssetException("Prepared environment differs from its declared content.");
            var library = world.GetAddon<AssetLibrary>();
            var previous = library.Entities.Values.FirstOrDefault(item => item.Get<AssetMetadata>().Id == content.Id);
            if (previous.IsValid && (Unsafe.IsNullRef(ref previous.GetOrNullRef<IblEnvironmentResource>())
                || previous.Get<IblEnvironmentResource>().Data.Write(Stream.Null) != content.Chunks[0].Id))
                throw new InvalidAssetException("Environment identity already has another kind or content revision.");
            // A capture may use this same immutable payload in another logical slot.
            // Each slot needs a distinct record identity; the payload arrays remain shared.
            environment = world.AcquireAsset(content.Id, () => record with { }, owner);
        }
        else if (prepared.Environment is { } e) environment = world.AcquireAsset(e, owner);
        return environment;
    }
}
