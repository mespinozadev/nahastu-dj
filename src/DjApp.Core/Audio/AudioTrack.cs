namespace DjApp.Core.Audio;

/// <summary>
/// Una pista ya decodificada en memoria: estéreo intercalado (L, R, L, R…) en float, a la frecuencia del motor.
/// Tenerla entera en memoria permite saltar, hacer cue y scratch sin esperar al disco.
/// </summary>
public sealed class AudioTrack
{
    public AudioTrack(string title, string path, float[] samples, int sampleRate)
    {
        if (samples.Length % 2 != 0) throw new ArgumentException("Se esperaba audio estéreo intercalado.", nameof(samples));
        Title = title;
        Path = path;
        Samples = samples;
        SampleRate = sampleRate;
    }

    public string Title { get; }
    public string Path { get; }
    public float[] Samples { get; }
    public int SampleRate { get; }
    public int FrameCount => Samples.Length / 2;
    public TimeSpan Duration => TimeSpan.FromSeconds((double)FrameCount / SampleRate);
}

/// <summary>Decodifica un archivo (MP3, WAV, FLAC…) a <see cref="AudioTrack"/> a la frecuencia pedida.</summary>
public interface ITrackDecoder
{
    Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken cancellationToken = default);
}
