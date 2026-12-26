using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Enquadramento da câmera de ação (2026-12-20): altura de quem age e acompanhar o corpo quadro a quadro.</summary>
public class CameraFramingTests
{
    private GameObject _camGo, _actor, _other;
    private Camera _cam;
    private CameraController _ctrl;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        _camGo = new GameObject("tmpcam");
        _cam = _camGo.AddComponent<Camera>();
        _cam.orthographic = true; _cam.aspect = 1.78f; _cam.orthographicSize = 8f;
        _ctrl = _camGo.AddComponent<CameraController>();
        _ctrl.Configure(_cam, Vector3.zero, 12f);
        _actor = new GameObject("ator");
        _other = new GameObject("alvo");
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_camGo); Object.DestroyImmediate(_actor); Object.DestroyImmediate(_other);
    }

    private static void LateUpdateOnce(CameraController c) =>
        typeof(CameraController).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, null);

    /// <summary>Põe a câmera olhando o ponto do chão <paramref name="g"/> com o giro dado, como o ApplyToCamera.</summary>
    private void AimAtGround(Vector2 g, float yaw)
    {
        var rot = Quaternion.Euler(World3D.CamPitch, yaw, 0f);
        _cam.transform.rotation = rot;
        _cam.transform.position = new Vector3(g.x, 0f, g.y) - rot * Vector3.forward * 60f;
    }

    [Test]
    public void GroundCenterFor_PutsAnElevatedPointAtTheScreenCenter()
    {
        foreach (float yaw in new[] { 0f, 6f, -6f, 15f })
            foreach (float y in new[] { 0f, 1.5f, 3f, 4.5f, 6.5f })
            {
                var p = new Vector3(12.3f, y, -7.8f);
                AimAtGround(CameraController.GroundCenterFor(p, yaw), yaw);
                var v = _cam.WorldToViewportPoint(p);
                Assert.AreEqual(0.5f, v.x, 1e-3f, $"horizontal (giro {yaw}, altura {y})");
                Assert.AreEqual(0.5f, v.y, 1e-3f, $"vertical (giro {yaw}, altura {y})");
            }
    }

    [Test]
    public void WithoutCompensation_AnElevatedUnitDriftsTowardTheTopOfTheScreen()
    {
        // O que acontecia: centrar só em x/z deixava a unidade de mesa 3,9 unidades acima do centro (parede: 5,6).
        var p = new Vector3(0f, 6.5f, 0f);
        AimAtGround(new Vector2(p.x, p.z), 0f);
        float offset = (_cam.WorldToViewportPoint(p).y - 0.5f) * 2f * _cam.orthographicSize;
        Assert.AreEqual(6.5f * Mathf.Cos(World3D.CamPitch * Mathf.Deg2Rad), offset, 0.01f);
        Assert.Greater(offset, 5f);
    }

    [Test]
    public void GroundCenterFor_FlatGroundKeepsXZ()
    {
        var c = CameraController.GroundCenterFor(new Vector3(4f, 0f, 9f), 6f);
        Assert.AreEqual(4f, c.x, 1e-5f);
        Assert.AreEqual(9f, c.y, 1e-5f);
    }

    [Test]
    public void ActionFollow_AimsAtTheActorIncludingHeight_AndKeepsFollowingWhenItMoves()
    {
        _actor.transform.position = new Vector3(10f, 4.5f, 20f);
        _ctrl.ActionFollow(_actor.transform, null, 9f, false, 0f);
        var expected = CameraController.GroundCenterFor(_actor.transform.position, 0f);
        Assert.AreEqual(expected.x, _ctrl.TargetCenter.x, 1e-3f);
        Assert.AreEqual(expected.y, _ctrl.TargetCenter.y, 1e-3f);
        Assert.Greater(_ctrl.TargetCenter.y, 20f + 4f, "mais à frente que o ponto do chão debaixo dele");

        // A unidade anda para cima de uma parede: o alvo da câmera acompanha no quadro seguinte, sem novo pedido.
        _actor.transform.position = new Vector3(18f, 6.5f, 31f);
        LateUpdateOnce(_ctrl);
        expected = CameraController.GroundCenterFor(_actor.transform.position, 0f);
        Assert.AreEqual(expected.x, _ctrl.TargetCenter.x, 1e-3f, "seguiu o ator em x");
        Assert.AreEqual(expected.y, _ctrl.TargetCenter.y, 1e-3f, "seguiu o ator em z e na altura");
    }

    [Test]
    public void ActionFollow_WithATarget_FramesTheMidpointOfTheTwoBodies()
    {
        _actor.transform.position = new Vector3(10f, 0f, 10f);
        _other.transform.position = new Vector3(20f, 3f, 16f);
        _ctrl.ActionFollow(_actor.transform, _other.transform, 9f, true, 0f);
        var mid = (_actor.transform.position + _other.transform.position) * 0.5f;
        var expected = CameraController.GroundCenterFor(mid, 0f);
        Assert.AreEqual(expected.x, _ctrl.TargetCenter.x, 1e-3f);
        Assert.AreEqual(expected.y, _ctrl.TargetCenter.y, 1e-3f);
    }
}
