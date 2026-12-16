using Sia.Asset;
using Sia.Engine.Example;
using Sia.Engine.Rendering;
using Sia.Math;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class ExampleBakedProbeTests
{
    private const string Path = "https://assets.invalid/field.siaprobe";

    private sealed class Source(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(Path, request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(bytes) });
        }
    }

    private static byte[] Encode(byte[] identity, uint size = 2)
    {
        var coefficients = new float4[9 * size * size * size];
        Array.Fill(coefficients, new float4(1, .5f, .25f, 1));
        using var output = new MemoryStream();
        new DiffuseProbeAsset(default, new(1), new(size), identity, coefficients).Write(output);
        return output.ToArray();
    }

    [Fact]
    public async Task MatchingProbeDataReachesGpuPackingAndSharesTheSceneLifetime()
    {
        var identity = new byte[32];
        identity[0] = 17;
        using var http = new HttpClient(new Source(Encode(identity)));
        var lighting = await LightingFiles.PrepareAsync(null, http, bakedProbes: Path);
        using var world = new World();
        var library = world.AcquireAddon<AssetLibrary>();
        var root = RenderAssetUse.Create(world);
        Assert.Throws<InvalidAssetException>(() => LightingFiles.AcquireBakedProbes(world, lighting, root, new byte[32]));
        Assert.Single(library.Entities);

        var acquired = LightingFiles.AcquireBakedProbes(world, lighting, root, identity);
        var data = acquired.Get<DiffuseProbeResource>().Data;
        Assert.Same(lighting.BakedProbes!.Data, data);
        Assert.Equal(8, data.Count);
        var packed = DiffuseProbeGpu.TextureData(data);
        Assert.Equal((Half)1, packed[0]);
        Assert.Equal((Half).5f, packed[1]);
        Assert.Equal((Half).25f, packed[2]);
        root.Destroy();
        Assert.False(acquired.IsValid);
        Assert.Empty(library.Entities);
    }

    [Fact]
    public async Task ProbeReaderAdmitsMaximumFieldAndRejectsOversizeOrBadChecksum()
    {
        var bytes = Encode(new byte[32], 16);
        Assert.Equal(DiffuseProbeAsset.MaximumEncodedBytes, bytes.Length);
        using var http = new HttpClient(new Source(bytes));
        var lighting = await LightingFiles.PrepareAsync(null, http, bakedProbes: Path);
        Assert.Equal(DiffuseProbeAsset.MaximumProbes, lighting.BakedProbes!.Data.Count);

        bytes[^1] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => LightingFiles.PrepareAsync(null, http, bakedProbes: Path));
        using var oversized = new HttpClient(new Source(new byte[bytes.Length + 1]));
        await Assert.ThrowsAsync<InvalidDataException>(() => LightingFiles.PrepareAsync(null, oversized, bakedProbes: Path));
    }
}
