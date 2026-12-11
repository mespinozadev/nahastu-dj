using System.Runtime.Versioning;
using DjApp.Core.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DjApp.Audio;

/// <summary>
/// Decodifica MP3, WAV, AIFF y, con los códecs de Windows (Media Foundation), FLAC, M4A/AAC y WMA.
/// Convierte a estéreo y a la frecuencia del motor.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NAudioTrackDecoder : ITrackDecoder
{
    public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken cancellationToken = default) =>
        Task.Run(() => Decode(path, sampleRate, cancellationToken), cancellationToken);

    private static AudioTrack Decode(string path, int sampleRate, CancellationToken ct)
    {
        using var reader = new AudioFileReader(path);
        ISampleProvider source = reader;

        source = source.WaveFormat.Channels switch
        {
            1 => new MonoToStereoSampleProvider(source),
            2 => source,
            var n => throw new NotSupportedException($"El archivo tiene {n} canales; solo se admiten mono y estéreo.")
        };

        if (source.WaveFormat.SampleRate != sampleRate)
        {
            source = new WdlResamplingSampleProvider(source, sampleRate);
        }

        var estimate = (long)Math.Ceiling(reader.TotalTime.TotalSeconds * sampleRate * 2) + sampleRate;
        var samples = new float[Math.Clamp(estimate, sampleRate * 2L, Array.MaxLength)];
        var count = 0;
        var buffer = new float[sampleRate * 2];

        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (count + read > samples.Length)
            {
                Array.Resize(ref samples, Math.Max(samples.Length * 3 / 2, count + read));
            }
            Array.Copy(buffer, 0, samples, count, read);
            count += read;
        }

        count -= count % 2;
        Array.Resize(ref samples, count);
        return new AudioTrack(Path.GetFileNameWithoutExtension(path), path, samples, sampleRate);
    }
}
