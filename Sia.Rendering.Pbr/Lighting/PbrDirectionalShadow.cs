namespace Sia.Engine.Rendering.Pbr;

internal static class PbrDirectionalShadow
{
    internal static float[] SplitDistances(ShadowAtlasConfig config, float near, float cameraFar)
    {
        var far = MathF.Min(cameraFar, config.ShadowDistance);
        if (!(far > near)) throw new ArgumentException("Shadow distance must exceed camera near plane.");
        var splits = CascadeSplitting.ComputeSplitDistances(near, far, config.CascadeCount, config.CascadeSplitLambda);
        if (config.DirectionalFarCascadeDistance is { } distance) {
            if (!float.IsFinite(distance) || distance <= 0)
                throw new ArgumentException("Directional far cascade distance must be finite and positive.");
            splits[^1] = System.Math.Clamp(distance, far, cameraFar);
        }
        return splits;
    }

    internal static void ValidateBias(float constant, float slope)
    {
        if (!float.IsFinite(constant) || constant < 0 || !float.IsFinite(slope) || slope < 0 || !float.IsFinite(constant + slope))
            throw new ArgumentException("Directional shadow receiver biases must be finite nonnegative world distances.");
    }
}
