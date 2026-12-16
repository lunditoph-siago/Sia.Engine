using Sia.Engine.Rendering.Pbr;

namespace Sia.Engine.Example;

internal static partial class ExampleContent
{
    internal static PbrSceneCatalog MapPaths(PbrSceneCatalog entry, Func<string, string> map)
        => entry with {
            Scene = map(entry.Scene),
            PackIndex = entry.PackIndex is { } pack ? map(pack) : null,
            Lightmaps = entry.Lightmaps is { } lightmaps ? map(lightmaps) : null,
            Environment = entry.Environment is { } environment ? map(environment) : null,
            DisplayTransform = entry.DisplayTransform is { } display ? map(display) : null,
            BakedProbes = entry.BakedProbes is { } probes ? map(probes) : null,
            ReflectionCaptures = entry.ReflectionCaptures.Select(map).ToArray(),
            ExplicitRasterInstances = entry.ExplicitRasterInstances.ToArray()
        };

    internal static async Task<PbrSceneCatalog> DefaultAsync(string assetsDirectory, HttpClient http,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsDirectory); ArgumentNullException.ThrowIfNull(http);
        cancellationToken.ThrowIfCancellationRequested();
        var remote = AssetInput.TryGetHttpUri(assetsDirectory, out var uri);
#if BROWSER
        if (!remote) throw new ArgumentException("Browser content requires an HTTP package directory.", nameof(assetsDirectory));
#endif
        string Resolve(string relative) {
            if (!remote) return Path.Combine(assetsDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            var root = new UriBuilder(uri!) { Path = uri!.AbsolutePath.TrimEnd('/') + "/" };
            return new UriBuilder(new Uri(root.Uri, relative)) { Query = uri.Query.TrimStart('?') }.Uri.AbsoluteUri;
        }
        using var input = await AssetInput.OpenAsync(Resolve(PbrSceneCatalog.FileName), http, cancellationToken);
        var bytes = await AssetInput.ReadBoundedAsync(input, PbrSceneCatalog.MaximumEncodedBytes, cancellationToken);
        PbrSceneCatalog Decode(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            return PbrSceneCatalog.Read(bytes.Span);
        }
#if BROWSER
        var catalog = await Program.BrowserOwner.RunCpuAsync(Decode, cancellationToken);
#else
        var catalog = Decode(cancellationToken);
#endif
#if BROWSER
        if (catalog.ReflectionCaptures.Length != 0)
            throw new NotSupportedException("Static reflection captures are not supported in browser packages.");
#endif
        return MapPaths(catalog, Resolve);
    }
}
