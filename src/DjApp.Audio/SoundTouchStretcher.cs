using DjApp.Core.Audio;
using SoundTouch;

namespace DjApp.Audio;

/// <summary>Keylock con SoundTouch (port a C# de SoundTouch.Net, LGPL): cambia el tempo sin tocar el tono.</summary>
public sealed class SoundTouchStretcher : ITimeStretcher
{
    private readonly SoundTouchProcessor _st;

    public SoundTouchStretcher(int sampleRate)
    {
        _st = new SoundTouchProcessor { SampleRate = sampleRate, Channels = 2, Tempo = 1.0, Pitch = 1.0 };
        // Búsqueda rápida: menos CPU en el hilo de audio, sin diferencia audible con música.
        _st.SetSetting(SettingId.UseQuickSeek, 1);
    }

    public double Tempo
    {
        get => _st.Tempo;
        set
        {
            if (Math.Abs(_st.Tempo - value) > 1e-6) _st.Tempo = value;
        }
    }

    public int AvailableFrames => _st.AvailableSamples;

    public void Put(ReadOnlySpan<float> stereo, int frames) => _st.PutSamples(stereo, frames);

    public int Receive(Span<float> stereo, int frames) => _st.ReceiveSamples(stereo, frames);

    public void Clear() => _st.Clear();
}
