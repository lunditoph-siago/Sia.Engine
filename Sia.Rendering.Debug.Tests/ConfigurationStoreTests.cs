using Sia.Engine.Configuration;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class ConfigurationStoreTests
{
    [Fact]
    public void ReplacingALayerPublishesOneSnapshotAndRevealsHiddenOverrides()
    {
        var schema = new ConfigurationSchema();
        var samples = schema.Register("samples", 1, static count => count > 0);
        var shadows = schema.Register("shadows", false);
        var store = new ConfigurationStore(schema);

        Assert.True(store.Apply(ConfigurationLayer.Session, new ConfigurationPatch(schema)
            .Set(samples, 8).Set(shadows, true)));
        var previous = store.Active;
        Assert.False(store.Set(ConfigurationLayer.Quality, samples, 4));
        Assert.Same(previous, store.Active);

        Assert.True(store.Replace(ConfigurationLayer.Session, new ConfigurationPatch(schema).Set(shadows, false)));
        var current = store.Active;
        Assert.Equal(previous.Revision + 1, current.Revision);
        Assert.Equal(8, previous.Get(samples));
        Assert.True(previous.Get(shadows));
        Assert.Equal(4, current.Get(samples));
        Assert.False(current.Get(shadows));
        Assert.True(current.HasChanged(previous, samples));
        Assert.Throws<ArgumentException>(() => store.Set(ConfigurationLayer.Session, samples, 0));
        Assert.Same(current, store.Active);
    }
}
