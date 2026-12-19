using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DjApp.Core.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DjApp.Audio;

/// <summary>
/// Decodifica MP3, WAV, AIFF y, con los códecs de Windows (Media Foundation), FLAC, M4A/AAC y WMA.
/// Convierte a estéreo y a la frecuencia del motor.
/// <para>
/// Media Foundation elige el lector por la extensión: un archivo cuyo contenido no corresponde a su extensión
/// (un MP3 llamado .m4a, una descarga a medias…) falla con 0xC00D36C4. En ese caso se mira el contenido y se
/// vuelve a intentar con el lector que toca. Si nada sirve, el error sale con un mensaje que se entiende.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NAudioTrackDecoder : ITrackDecoder
{
    // Errores de Media Foundation que se explican aparte.
    private const int UnsupportedByteStream = unchecked((int)0xC00D36C4); // MF_E_UNSUPPORTED_BYTESTREAM_TYPE
    private const int InvalidFileFormat = unchecked((int)0xC00D36C3);     // MF_E_INVALID_FILE_FORMAT
    private const int CodecNotFound = unchecked((int)0xC00D5212);         // MF_E_TOPO_CODEC_NOT_FOUND
    private const int NotAvailable = unchecked((int)0xC00D36B9);          // MF_E_NO_MORE_TYPES / tipo de medio no válido

    public async Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken cancellationToken = default)
    {
        // El error se recoge dentro del hilo y se relanza aquí: así no escapa de nuestro código hacia Task.Run
        // y el depurador de Visual Studio no se para con "excepción no controlada por el usuario"
        // (el motor ya la captura y la muestra como aviso).
        var (track, error) = await Task.Run(() => TryDecode(path, sampleRate, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
        return track!;
    }

    private static (AudioTrack? Track, Exception? Error) TryDecode(string path, int sampleRate, CancellationToken ct)
    {
        try
        {
            return (Decode(path, sampleRate, ct), null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private static AudioTrack Decode(string path, int sampleRate, CancellationToken ct)
    {
        using var reader = Open(path);
        ISampleProvider source = reader as ISampleProvider ?? reader.ToSampleProvider();

        source = source.WaveFormat.Channels switch
        {
            1 => new MonoToStereoSampleProvider(source),
            2 => source,
            var n => throw new NotSupportedException($"«{Path.GetFileName(path)}» tiene {n} canales; solo se admiten mono y estéreo.")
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

        if (count == 0)
        {
            throw new InvalidDataException($"«{Path.GetFileName(path)}» no tiene audio (está vacío o dañado).");
        }

        count -= count % 2;
        Array.Resize(ref samples, count);
        return new AudioTrack(Path.GetFileNameWithoutExtension(path), path, samples, sampleRate);
    }

    /// <summary>Abre el archivo: primero por la extensión y, si falla, por lo que dice su contenido.</summary>
    private static WaveStream Open(string path)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"«{name}» ya no está en {Path.GetDirectoryName(path)}.", path);
        }

        Exception first;
        try
        {
            return new AudioFileReader(path);
        }
        catch (Exception ex) when (ex is not (UnauthorizedAccessException or IOException))
        {
            first = ex;
        }

        try
        {
            return Sniff(path) switch
            {
                Content.Mp3 => new Mp3FileReader(path),
                Content.Wave => new WaveFileReader(path),
                Content.Aiff => new AiffFileReader(path),
                // Sin URL, Media Foundation mira el contenido en vez de la extensión.
                _ => new StreamMediaFoundationReader(new MemoryStream(File.ReadAllBytes(path), writable: false)),
            };
        }
        catch (Exception)
        {
            // nos quedamos con el primer error, que es el que explica el problema
        }

        throw new NotSupportedException(Explain(name, first), first);
    }

    private enum Content { Unknown, Mp3, Wave, Aiff }

    /// <summary>Qué es el archivo según sus primeros bytes, sin fiarse de la extensión.</summary>
    private static Content Sniff(string path)
    {
        Span<byte> head = stackalloc byte[12];
        using (var file = File.OpenRead(path))
        {
            if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < 4) return Content.Unknown;
        }
        if (head[..4].SequenceEqual("RIFF"u8) || head[..4].SequenceEqual("RF64"u8)) return Content.Wave;
        if (head[..4].SequenceEqual("FORM"u8)) return Content.Aiff;
        if (head[..3].SequenceEqual("ID3"u8)) return Content.Mp3;
        if (head[0] == 0xFF && (head[1] & 0xE0) == 0xE0 && (head[1] & 0x06) != 0) return Content.Mp3; // cabecera de trama MPEG
        return Content.Unknown;
    }

    private static string Explain(string name, Exception error) => error switch
    {
        COMException { HResult: UnsupportedByteStream or InvalidFileFormat } =>
            $"Windows no reconoce el contenido de «{name}»: puede estar dañado, ser una descarga incompleta o no ser de verdad un {Path.GetExtension(name).TrimStart('.').ToUpperInvariant()}.",
        COMException { HResult: CodecNotFound or NotAvailable } =>
            $"Falta el códec de Windows para abrir «{name}» (en Windows N hay que instalar el Media Feature Pack).",
        COMException com => $"Windows no pudo abrir «{name}» (error 0x{com.HResult:X8}).",
        _ => $"No se pudo abrir «{name}»: {error.Message}",
    };
}
