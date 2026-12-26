using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish.EditorTools
{
    /// <summary>
    /// Camadas locais da música: comprimidas na memória (as três em PCM ocupariam 124 MB). Vorbis mantém o número
    /// exato de amostras, então as camadas continuam juntas e o loop não ganha buraco.
    /// </summary>
    public class BattleMusicImport : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Resources/Audio/Local/")) return;
            var importer = (AudioImporter)assetImporter;
            var s = importer.defaultSampleSettings;
            bool layer = System.IO.Path.GetFileName(assetPath).StartsWith("camada_");
            s.loadType = layer ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = layer ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.PCM;
            if (layer) s.quality = 0.8f;
            s.preloadAudioData = true;
            importer.defaultSampleSettings = s;
        }
    }
}
