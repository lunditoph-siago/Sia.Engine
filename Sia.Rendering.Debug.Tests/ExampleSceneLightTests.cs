using Sia.Engine.Example;
using Sia.Engine.Lighting;
using Sia.Engine.Rendering;
using Sia.Engine.Rendering.Pbr;
using Sia.Math;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class ExampleSceneLightTests
{
    private static PbrSceneLight Point(float3 color, float intensity)
        => new(Guid.NewGuid(), PbrSceneLightKind.Point, color, intensity, float3.zero, float3.zero, CastShadows: true);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void OnlyRadiatingPointCastersReserveCubeFaces(int active)
    {
        var lights = Enumerable.Range(0, 23).Select(_ => Point(new(1), 0)).ToList();
        lights.Add(Point(float3.zero, 1));
        lights.Add(Point(new(1), 1) with { CastShadows = false });
        lights.AddRange(Enumerable.Range(0, active).Select(_ => Point(new(0, 1, 0), 1)));
        lights.Add(new(Guid.NewGuid(), PbrSceneLightKind.Directional, new(1), 0,
            float3.zero, new(0, -1, 0), CastShadows: true));
        var sky = new ProceduralSky { SunRadiance = float3.zero };
        var scene = PbrSceneData.Create([], []).WithLights([.. lights]);
        using var world = new World();

        var entities = LightingFiles.PublishSceneLights(world, scene, sky);

        Assert.Equal(active, world.GetAddon<ShadowAtlasConfig>().MaxShadowedPointLights);
        Assert.Same(sky, world.GetAddon<EnvironmentLighting>().Sky);
        Assert.Equal(lights.Count, entities.Length);
        for (var i = 0; i < entities.Length; i++) {
            Assert.Equal(lights[i].CastShadows, entities[i].Contains<ShadowCaster>());
            Assert.Equal(new LightColor(lights[i].Color, lights[i].Intensity), entities[i].Get<LightColor>());
        }
    }

    [Fact]
    public void PointShadowRangeMustClearItsNearPlane()
    {
        var point = Point(new(1), 1);
        Assert.Equal(1, PbrSceneCatalog.RequiredPointShadowCapacity([point]));
        Assert.Equal(1, PbrSceneCatalog.RequiredPointShadowCapacity([point with { Range = .051f }]));
        Assert.Throws<ArgumentException>(() => PbrSceneCatalog.RequiredPointShadowCapacity([point with { Range = .05f }]));
        Assert.Equal(0, PbrSceneCatalog.RequiredPointShadowCapacity([point with { Range = .05f, Intensity = 0 }]));
    }

    [Fact]
    public void ActiveDirectionalAndSpotShadowsMustFitTheAtlas()
    {
        static PbrSceneLight Sun() => new(Guid.NewGuid(), PbrSceneLightKind.Directional, new(1), 1,
            float3.zero, new(0, -1, 0), CastShadows: true);
        static PbrSceneLight Spot() => new(Guid.NewGuid(), PbrSceneLightKind.Spot, new(1), 1,
            float3.zero, new(0, -1, 0), 10, .2f, .4f, true);

        PbrSceneLight[] lights = [Sun() with { Intensity = 0 }, Sun(), Spot(), Spot(), Spot(), Spot(),
            Spot() with { Intensity = 0 }, Spot() with { CastShadows = false }];
        var scene = PbrSceneData.Create([], []).WithLights(lights);
        using var world = new World();
        Assert.Equal(lights.Length, LightingFiles.PublishSceneLights(world, scene, null).Length);
        Assert.Equal(4, world.GetAddon<ShadowAtlasConfig>().MaxShadowedSpotLights);
        Assert.Throws<ArgumentException>(() => PbrSceneCatalog.RequiredPointShadowCapacity([.. lights, Sun()]));
        Assert.Throws<ArgumentException>(() => PbrSceneCatalog.RequiredPointShadowCapacity([.. lights, Spot()]));
    }

    [Fact]
    public void ExcessRadiatingPointCastersFailBeforePublication()
    {
        var lights = Enumerable.Range(0, 5).Select(_ => Point(new(1), 1)).ToArray();
        var scene = PbrSceneData.Create([], []).WithLights(lights);
        using var world = new World();

        Assert.Throws<ArgumentException>(() => LightingFiles.PublishSceneLights(world, scene, null));
        Assert.False(world.TryGetAddon<ShadowAtlasConfig>(out _));
        Assert.False(world.TryGetAddon<EnvironmentLighting>(out _));
    }
}
