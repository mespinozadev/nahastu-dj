using System.Runtime.Versioning;
using DjApp.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DjApp.Audio;

/// <summary>
/// Salida de audio por WASAPI (modo compartido). Abre la tarjeta en su propio formato de mezcla,
/// así no hace falta convertir: si es la de la Party Mix (4 canales), el master va a 1-2 y los auriculares a 3-4.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiAudioOutput : IDisposable
{
    private readonly MMDevice _device;
    private readonly WasapiOut _out;
    private readonly WaveFormat _format;

    public WasapiAudioOutput(string? deviceMatch, int latencyMs = 30)
    {
        using var enumerator = new MMDeviceEnumerator();
        _device = (deviceMatch is null
                      ? null
                      : enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                          .FirstOrDefault(d => d.FriendlyName.Contains(deviceMatch, StringComparison.OrdinalIgnoreCase)))
                  ?? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

        var mix = _device.AudioClient.MixFormat;
        _format = mix.BitsPerSample == 32
            ? mix
            : new WaveFormatExtensible(mix.SampleRate, 32, mix.Channels);

        DeviceName = _device.FriendlyName;
        SampleRate = _format.SampleRate;
        Channels = _format.Channels;
        _out = new WasapiOut(_device, AudioClientShareMode.Shared, true, latencyMs);
    }

    public string DeviceName { get; }
    public int SampleRate { get; }
    public int Channels { get; }

    public static IReadOnlyList<string> RenderDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(d => $"{d.FriendlyName} ({d.AudioClient.MixFormat.Channels} canales, {d.AudioClient.MixFormat.SampleRate} Hz)")
            .ToList();
    }

    public void Start(Mixer mixer)
    {
        if (mixer.SampleRate != SampleRate)
            throw new InvalidOperationException($"El mezclador va a {mixer.SampleRate} Hz y la tarjeta a {SampleRate} Hz.");
        _out.Init(new MixerWaveProvider(mixer, _format));
        _out.Play();
    }

    public void Dispose()
    {
        _out.Stop();
        _out.Dispose();
        _device.Dispose();
    }

    /// <summary>Puente entre el mezclador (floats) y WASAPI (bytes).</summary>
    private sealed class MixerWaveProvider(Mixer mixer, WaveFormat format) : IWaveProvider
    {
        private float[] _scratch = new float[4096];

        public WaveFormat WaveFormat => format;

        public int Read(byte[] buffer, int offset, int count)
        {
            var channels = format.Channels;
            var frames = count / (4 * channels);
            var samples = frames * channels;
            if (_scratch.Length < samples) _scratch = new float[samples];

            if (channels >= 2)
            {
                mixer.Render(_scratch, frames, channels);
            }
            else
            {
                Array.Clear(_scratch, 0, samples);
            }

            Buffer.BlockCopy(_scratch, 0, buffer, offset, samples * 4);
            return samples * 4;
        }
    }
}
