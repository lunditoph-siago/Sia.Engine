using System.Text;
using System.Text.Json;
using Sia.Engine.Example;
using Sia.Engine.Rendering;
using Sia.Engine.Rendering.Pbr;
using Sia.Math;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class ExampleSceneCatalogTests
{
    private static readonly string Folder = "Content/" + new string('a', 64) + "/";
    private static readonly Guid Camera = Guid.NewGuid();
    private static readonly Guid Alternate = Guid.NewGuid();
    private static readonly PbrSceneData Scene = PbrSceneData.Create([], []).WithCameras([
        new(Camera, default, quaternion.identity, 1, .1f, 100),
        new(Alternate, default, quaternion.identity, 1, .1f, 100)
    ]);
    private static readonly PbrSceneCatalog Catalog = new() {
        SchemaVersion = PbrSceneCatalog.CurrentVersion,
        Scene = Folder + Guid.NewGuid().ToString("N") + ".siascene",
        Environment = Folder + Guid.NewGuid().ToString("N") + ".siaasset",
        DisplayTransform = Folder + Guid.NewGuid().ToString("N") + ".siaasset",
        BakedProbes = Folder + Guid.NewGuid().ToString("N") + ".siaprobe",
        Camera = Camera,
        LightingCamera = Camera,
        DirectionalFarCascadeDistance = 64
    };

    [Fact]
    public async Task PublishedCatalogLaunchesItsCameraAndStaticLightingWithoutFlags()
    {
        var directory = Directory.CreateTempSubdirectory("sia-catalog-");
        var path = Path.Combine(directory.FullName, PbrSceneCatalog.FileName);
        try {
            File.WriteAllBytes(path, Catalog.Encode());
            using var http = new HttpClient();
            var entry = await ExampleContent.DefaultAsync(directory.FullName, http);
            var defaults = SceneOptions.Parse([]).WithSceneDefaults(entry, Scene);
            Assert.Equal(ScenePipeline.Pbr, defaults.Pipeline);
            Assert.Equal(RenderQuality.Medium, defaults.Quality);
            Assert.Equal(Camera, defaults.AuthoredCamera?.Id);
            Assert.Equal(64f, defaults.DirectionalFarCascadeDistance);
            Assert.Equal(Path.GetFullPath(Catalog.BakedProbes!, directory.FullName), defaults.BakedProbes);
            Assert.Equal(Path.GetFullPath(Catalog.DisplayTransform!, directory.FullName), entry.DisplayTransform);
        }
        finally {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public async Task HttpCatalogMapsProbeAndSceneIntoTheSameSnapshot()
    {
        using var http = new HttpClient(new CatalogHandler());
        var entry = await ExampleContent.DefaultAsync("https://assets.invalid/scene?rev=123", http);
        Assert.Equal($"https://assets.invalid/scene/{Catalog.Scene}?rev=123", entry.Scene);
        Assert.Equal($"https://assets.invalid/scene/{Catalog.BakedProbes}?rev=123", entry.BakedProbes);
    }

    private sealed class CatalogHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("https://assets.invalid/scene/catalog.json?rev=123", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Catalog.Encode()) });
        }
    }

    [Theory]
    [InlineData("low", true)]
    [InlineData("medium", true)]
    [InlineData("high", false)]
    public void CameraOverrideAndDynamicGiRespectLightingScope(string quality, bool staticGi)
    {
        var selected = SceneOptions.Parse(["--quality", quality, "--camera", Camera.ToString("N")])
            .WithSceneDefaults(Catalog, Scene);
        Assert.Equal(staticGi ? Catalog.BakedProbes : null, selected.BakedProbes);
        Assert.Equal(64f, selected.DirectionalFarCascadeDistance);

        var options = SceneOptions.Parse(["--quality", quality, "--camera", Alternate.ToString()]);
        var scoped = options.WithSceneDefaults(Catalog, Scene);
        Assert.Equal(Alternate, scoped.AuthoredCamera?.Id);
        Assert.Null(scoped.BakedProbes);
        Assert.Null(scoped.DirectionalFarCascadeDistance);
        var global = options.WithSceneDefaults(Catalog with { LightingCamera = null }, Scene);
        Assert.Equal(staticGi ? Catalog.BakedProbes : null, global.BakedProbes);
        Assert.Equal(64f, global.DirectionalFarCascadeDistance);
    }

    [Fact]
    public void CameraIdsMustBelongToTheSceneEvenWhenOverridden()
    {
        var missing = Guid.NewGuid();
        var options = SceneOptions.Parse(["--camera", Alternate.ToString()]);
        Assert.Throws<ArgumentException>(() => options.WithSceneDefaults(Catalog with { Camera = missing }, Scene));
        Assert.Throws<ArgumentException>(() => options.WithSceneDefaults(Catalog with { LightingCamera = missing }, Scene));
        Assert.Throws<ArgumentException>(() => SceneOptions.Parse(["--camera", missing.ToString()]).WithSceneDefaults(Catalog, Scene));
    }

    [Fact]
    public void RejectsWrongSnapshotSuffixCameraOrDistance()
    {
        foreach (var invalid in new[] {
            Catalog with { BakedProbes = Catalog.BakedProbes!.Replace(Folder, "Content/" + new string('b', 64) + "/") },
            Catalog with { BakedProbes = Catalog.Environment },
            Catalog with { BakedProbes = Folder + "../escape.siaprobe" },
            Catalog with { LightingCamera = Guid.Empty },
            Catalog with { Camera = Guid.Empty },
            Catalog with { DirectionalFarCascadeDistance = 0 },
            Catalog with { DirectionalFarCascadeDistance = float.PositiveInfinity },
            Catalog with { SchemaVersion = 0 }
        }) Assert.Throws<InvalidDataException>(() => invalid.Encode());
    }

    [Fact]
    public void OnlyTheCurrentStrictSingleSceneLayoutIsAccepted()
    {
        var json = Encoding.UTF8.GetString(Catalog.Encode());
        foreach (var key in new[] { "scene", "unknown" }) {
            var duplicate = Encoding.UTF8.GetBytes($"{{\"{key}\": \"extra\",{json[1..]}");
            Assert.Throws<JsonException>(() => PbrSceneCatalog.Read(duplicate));
        }
        Assert.Throws<JsonException>(() => PbrSceneCatalog.Read("{}"u8));
        Assert.Throws<InvalidDataException>(() => PbrSceneCatalog.Read(new byte[PbrSceneCatalog.MaximumEncodedBytes + 1]));
    }
}
