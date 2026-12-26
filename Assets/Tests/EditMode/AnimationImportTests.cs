using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

/// <summary>
/// Animações importadas com redução de chaves (2026-12-26): sem ela, cada osso guarda uma chave por quadro, os cinco corpos ocupam
/// 680 MB de memória e a versão web passa do limite de 100 MB por arquivo do GitHub Pages.
/// </summary>
public class AnimationImportTests
{
    [Test]
    public void CharacterAnimations_AreImportedWithKeyframeReduction()
    {
        var wrong = new List<string>(); int seen = 0;
        foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { "Assets/Art/Characters", "Assets/Art/Monsters" }).Select(AssetDatabase.GUIDToAssetPath).Distinct())
        {
            if (!(AssetImporter.GetAtPath(path) is ModelImporter m) || !m.importAnimation || m.animationType == ModelImporterAnimationType.None || m.animationType == ModelImporterAnimationType.Human) continue;
            seen++;
            // KeyframeReductionAndCompression também não serve: tirava os dedos até 12 cm do lugar.
            if (m.animationCompression != ModelImporterAnimationCompression.KeyframeReduction || m.animationRotationError > 0.101f || m.animationPositionError > 0.101f) wrong.Add(path);
        }
        Assert.Greater(seen, 50); Assert.IsEmpty(wrong, "Animation > Anim. Compression = Keyframe Reduction, erros de giro e posição em 0,1:\n" + string.Join("\n", wrong));
    }
}
