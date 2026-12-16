using Sia;
using Sia.Engine;
using Sia.Engine.Rendering.Pbr;
using CameraComponent = Sia.Engine.Camera.Camera;

namespace Sia.Engine.Example;

internal sealed partial class SceneExampleApp
{
    private readonly PbrSceneCamera? _authoredCamera;

    private bool ApplyAuthoredCamera()
    {
        if (_authoredCamera is not { } source) return false;
        var aspect = (float)System.Math.Max(1, _framebufferWidth) / System.Math.Max(1, _framebufferHeight);
        _camera.Get<CameraComponent>() = new(source.GetVerticalFov(aspect), source.Near, source.Far);
        _sceneWorld!.Execute(_camera, new Transform.SetPosition(source.Position));
        _sceneWorld.Execute(_camera, new Transform.SetRotation(source.Rotation));
        return true;
    }
}
