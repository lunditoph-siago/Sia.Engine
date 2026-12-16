using System.Runtime.InteropServices;
using Sia.Engine.Rendering;
using Sia.Engine.Rendering.Pbr;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class PbrDirectionalShadowTests
{
    [Fact]
    public void DefaultsAreWorldDistancesAndKeepTheExistingUniformLayout()
    {
        var config = new ShadowAtlasConfig();
        Assert.Null(config.DirectionalFarCascadeDistance);
        Assert.Equal(.001f, config.DirectionalShadowConstantBias);
        Assert.Equal(.002f, config.DirectionalShadowSlopeBias);
        PbrDirectionalShadow.ValidateBias(config.DirectionalShadowConstantBias, config.DirectionalShadowSlopeBias);
        Assert.Equal(512, Marshal.SizeOf<PbrFrame>());
        Assert.Equal(368, Marshal.OffsetOf<PbrFrame>(nameof(PbrFrame.Splits)).ToInt32());
        Assert.Equal(384, Marshal.OffsetOf<PbrFrame>(nameof(PbrFrame.Direction0)).ToInt32());
        Assert.Equal(400, Marshal.OffsetOf<PbrFrame>(nameof(PbrFrame.Radiance0)).ToInt32());
    }

    [Theory]
    [InlineData(1, 64, 100, 64)]
    [InlineData(2, 64, 50, 50)]
    [InlineData(3, 64, 100, 64)]
    [InlineData(3, 20, 100, 30)]
    [InlineData(3, 64, 25, 25)]
    public void OnlyTheLastDirectionalCascadeExtendsToTheRequestedDistance(int count, float distance, float cameraFar, float expected)
    {
        var config = new ShadowAtlasConfig { CascadeCount = count, ShadowDistance = 30 };
        var original = PbrDirectionalShadow.SplitDistances(config, .1f, cameraFar);
        config.DirectionalFarCascadeDistance = distance;
        var extended = PbrDirectionalShadow.SplitDistances(config, .1f, cameraFar);

        Assert.Equal(MathF.Min(cameraFar, 30), original[^1]);
        Assert.Equal(original[..^1], extended[..^1]);
        Assert.Equal(expected, extended[^1]);
        Assert.Equal(30, config.ShadowDistance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void RejectsInvalidDirectionalFarCascadeDistance(float distance)
    {
        var config = new ShadowAtlasConfig { DirectionalFarCascadeDistance = distance };
        Assert.Throws<ArgumentException>(() => PbrDirectionalShadow.SplitDistances(config, .1f, 100));
    }

    [Theory]
    [InlineData(-.001f, .002f)]
    [InlineData(.001f, -.002f)]
    [InlineData(float.NaN, .002f)]
    [InlineData(.001f, float.NaN)]
    [InlineData(float.PositiveInfinity, .002f)]
    [InlineData(.001f, float.PositiveInfinity)]
    [InlineData(float.MaxValue, float.MaxValue)]
    public void InvalidPhysicalOffsetsAreRejected(float constant, float slope)
        => Assert.Throws<ArgumentException>(() => PbrDirectionalShadow.ValidateBias(constant, slope));

    [Fact]
    public void DisabledAndConstantOnlyOffsetsAreAllowed()
    {
        PbrDirectionalShadow.ValidateBias(0, 0);
        PbrDirectionalShadow.ValidateBias(.001f, 0);
        PbrDirectionalShadow.ValidateBias(0, .002f);
    }
}
