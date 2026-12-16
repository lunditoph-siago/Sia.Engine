using Sia.Engine.Example;
using Sia.Engine.Rendering.Pbr;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class ExampleRasterSelectionTests
{
    private static PbrSceneCatalog Entry(Guid[] instances) => new() {
        SchemaVersion = PbrSceneCatalog.CurrentVersion,
        Scene = "Content/" + new string('a', 64) + "/" + new Guid("14000000-0000-0000-0000-000000000001").ToString("N") + ".siascene",
        ExplicitRasterInstances = instances
    };

    [Fact]
    public void CatalogRejectsInvalidOrRepeatedAuthoredSelections()
    {
        Assert.Throws<InvalidDataException>(() => Entry([Guid.Empty]).Validate());
        var id = Guid.NewGuid();
        Assert.Throws<InvalidDataException>(() => Entry([id, id]).Validate());
        Assert.Throws<InvalidDataException>(() => Entry(null!).Validate());
        var excessive = Enumerable.Range(0, 4097).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Throws<InvalidDataException>(() => Entry(excessive).Validate());
    }

    [Fact]
    public void MappingKeepsTheSameAuthoredIdsInAnIndependentSnapshot()
    {
        var id = Guid.NewGuid(); var entry = Entry([id]);
        entry.Validate();
        var mapped = ExampleContent.MapPaths(entry, path => "https://assets.invalid/" + path);
        Assert.Equal(entry.ExplicitRasterInstances, mapped.ExplicitRasterInstances);
        entry.ExplicitRasterInstances[0] = Guid.NewGuid();
        Assert.Equal(id, mapped.ExplicitRasterInstances[0]);
    }
}
