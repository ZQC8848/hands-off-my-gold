using UnityEditor;
using UnityEngine;

/// <summary>
/// Assets/Resources/Sfx 和 Assets/Resources/Music 下音频的导入设置。
/// 音效：单声道、Vorbis、载入时解压（短，要低延迟）。音乐：立体声、Vorbis、流式播放（长，不占内存）。
/// </summary>
public class SfxImport : AssetPostprocessor
{
    void OnPreprocessAudio()
    {
        bool sfx = assetPath.StartsWith("Assets/Resources/Sfx/");
        bool music = assetPath.StartsWith("Assets/Resources/Music/");
        if (!sfx && !music)
            return;
        var imp = (AudioImporter)assetImporter;
        imp.forceToMono = sfx;
        imp.loadInBackground = false;
        var s = imp.defaultSampleSettings;
        s.compressionFormat = AudioCompressionFormat.Vorbis;
        s.quality = sfx ? 0.7f : 0.5f;
        s.loadType = sfx ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.Streaming;
        s.preloadAudioData = sfx;
        imp.defaultSampleSettings = s;
    }
}
