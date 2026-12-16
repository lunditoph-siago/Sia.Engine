using System.Text.Json;
using System.Text.Json.Serialization;
using Sia.Asset;
using Sia.Math;

namespace Sia.Engine.Rendering.Pbr;

/// <summary>One launchable PBR scene and its lighting, relative to one immutable content snapshot.</summary>
public sealed partial record PbrSceneCatalog
{
    public const string FileName = "catalog.json";
    public const int MaximumEncodedBytes = 16 * 1024;
    public const int CurrentVersion = 2;

    public required int SchemaVersion { get; init; }
    public required string Scene { get; init; }
    public string? PackIndex { get; init; }
    public string? Lightmaps { get; init; }
    public string? Environment { get; init; }
    public string? DisplayTransform { get; init; }
    public string? BakedProbes { get; init; }
    public Guid? Camera { get; init; }
    public Guid? LightingCamera { get; init; }
    public float? DirectionalFarCascadeDistance { get; init; }
    public string[] ReflectionCaptures { get; init; } = [];
    public Guid[] ExplicitRasterInstances { get; init; } = [];

    /// <summary>Validate the scene light budget and return the cube count to allocate before view creation.</summary>
    public static int RequiredPointShadowCapacity(ReadOnlySpan<PbrSceneLight> lights)
    {
        var directionals = 0;
        var locals = 0;
        var shadowedPoints = 0;
        var shadowedSpots = 0;
        var shadowedDirectionals = 0;
        foreach (var light in lights) {
            var active = math.any(light.Color * light.Intensity != 0);
            if (light.Kind == PbrSceneLightKind.Directional) {
                directionals++;
                if (active && light.CastShadows) shadowedDirectionals++;
                continue;
            }
            if (!active) continue;
            locals++;
            if (!light.CastShadows) continue;
            if (light.Kind == PbrSceneLightKind.Point) {
                if (light.Range is > 0 and <= PbrPointShadow.NearPlane)
                    throw new ArgumentException("Point shadows require an unbounded range or a range beyond the near plane.");
                shadowedPoints++;
            }
            else shadowedSpots++;
        }
        if (directionals > 4 || locals > 256)
            throw new ArgumentException("Authored scene exceeds four directional or 256 active local lights.");
        if (shadowedPoints > 4)
            throw new ArgumentException($"Scene requires {shadowedPoints} active shadowed point lights. The limit is four.");
        if (shadowedSpots > 4 || shadowedDirectionals > 1)
            throw new ArgumentException("Active shadows support one directional and four spot lights.");
        return shadowedPoints;
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
        MaxDepth = 4, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true)]
    [JsonSerializable(typeof(PbrSceneCatalog))]
    private partial class CatalogJsonContext : JsonSerializerContext;

    public static PbrSceneCatalog Read(ReadOnlySpan<byte> bytes)
    {
        CheckLength(bytes.Length);
        var catalog = JsonSerializer.Deserialize(bytes, CatalogJsonContext.Default.PbrSceneCatalog)
            ?? throw new InvalidDataException("A scene catalog must be an object.");
        catalog.Validate();
        return catalog;
    }

    public byte[] Encode()
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, CatalogJsonContext.Default.PbrSceneCatalog);
        CheckLength(bytes.Length);
        return bytes;
    }

    private static void CheckLength(int length)
    {
        if (length > MaximumEncodedBytes) throw new InvalidDataException("Scene catalog exceeds 16 KiB.");
    }

    public void Validate()
    {
        if (SchemaVersion != CurrentVersion) throw new InvalidDataException("Unsupported scene catalog version.");
        if (Camera == Guid.Empty || LightingCamera == Guid.Empty)
            throw new InvalidDataException("Camera IDs must be nonempty.");
        if (DirectionalFarCascadeDistance is { } distance && (!float.IsFinite(distance) || distance <= 0))
            throw new InvalidDataException("The far cascade distance must be finite and positive.");
        if (ExplicitRasterInstances is null || ExplicitRasterInstances.Length > 4096
            || ExplicitRasterInstances.Contains(Guid.Empty)
            || ExplicitRasterInstances.Distinct().Count() != ExplicitRasterInstances.Length)
            throw new InvalidDataException("Explicit Raster selections require distinct nonempty scene instance IDs within the selection bound.");
        if (ReflectionCaptures is null || ReflectionCaptures.Length > 16
            || ReflectionCaptures.Distinct(StringComparer.Ordinal).Count() != ReflectionCaptures.Length)
            throw new InvalidDataException("A scene permits at most sixteen distinct reflection captures.");

        var parts = Scene?.Split('/');
        if (parts is not ["Content", { Length: 64 } hash, _]
            || hash.Any(value => value is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
            throw new InvalidDataException("Scene paths require Content/<sha256>/<uuid>.siascene.");
        var folder = "Content/" + hash + "/";
        CheckPath(Scene, ".siascene");
        if (PackIndex is not null) {
            var name = PayloadName(PackIndex, ".siapack");
            _ = new AssetChunk(name, 1);
        }
        if (Lightmaps is not null) CheckPath(Lightmaps, ".siaasset");
        if (Environment is not null) CheckPath(Environment, ".siaasset");
        if (DisplayTransform is not null) CheckPath(DisplayTransform, ".siaasset");
        if (BakedProbes is not null) CheckPath(BakedProbes, ".siaprobe");
        foreach (var capture in ReflectionCaptures) CheckPath(capture, ".siaasset");

        void CheckPath(string? path, string suffix)
        {
            var name = PayloadName(path, suffix);
            if (!Guid.TryParseExact(name, "N", out var id) || id == Guid.Empty || name != id.ToString("N"))
                throw new InvalidDataException("A scene payload must have a nonempty lowercase UUID.");
        }

        string PayloadName(string? path, string suffix)
        {
            if (path is null || !path.StartsWith(folder, StringComparison.Ordinal)
                || !path.EndsWith(suffix, StringComparison.Ordinal) || path.Length <= folder.Length + suffix.Length)
                throw new InvalidDataException("Scene payloads must belong to the selected snapshot and use the expected suffix.");
            return path[folder.Length..^suffix.Length];
        }
    }
}
