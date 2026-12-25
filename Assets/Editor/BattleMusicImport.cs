using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish.EditorTools
{
    /// <summary>Clipes locais da música: PCM e descompactados, para loop e agendamento exatos.</summary>
    public class BattleMusicImport : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Resources/Audio/Local/")) return;
            var importer = (AudioImporter)assetImporter;
            var s = importer.defaultSampleSettings;
            s.loadType = AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.PCM;
            s.preloadAudioData = true;
            importer.defaultSampleSettings = s;
        }
    }
}
