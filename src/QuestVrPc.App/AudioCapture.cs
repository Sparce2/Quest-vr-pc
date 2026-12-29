using NAudio.Wave;
using QuestVrPc.Core;

namespace QuestVrPc.App;

/// <summary>Captura o som que o PC está tocando (WASAPI loopback).</summary>
public sealed class AudioCapture : IDisposable
{
    private readonly WasapiLoopbackCapture _capture = new();

    public AudioCapture(Action<int, byte[]> onPcm)
    {
        var format = _capture.WaveFormat;
        // O mix do Windows é float 32 bits; PCM 16 só em drivers raros.
        var isFloat = format.BitsPerSample == 32;
        _capture.DataAvailable += (_, e) =>
        {
            var pcm = AudioConvert.ToPcm16Stereo(e.Buffer.AsSpan(0, e.BytesRecorded), format.Channels, isFloat);
            if (pcm.Length > 0) onPcm(format.SampleRate, pcm);
        };
        _capture.StartRecording();
    }

    public void Dispose()
    {
        try { _capture.StopRecording(); } catch (Exception) { /* dispositivo removido */ }
        _capture.Dispose();
    }
}
