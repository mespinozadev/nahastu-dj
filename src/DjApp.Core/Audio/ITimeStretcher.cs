namespace DjApp.Core.Audio;

/// <summary>
/// Cambia la velocidad del audio sin cambiar el tono (keylock). Trabaja en estéreo intercalado:
/// entran frames de la pista y salen frames ya estirados o encogidos según <see cref="Tempo"/>.
/// Lo usa el hilo de audio: las implementaciones no deben reservar memoria en cada bloque.
/// </summary>
public interface ITimeStretcher
{
    /// <summary>1 = velocidad original; 1,05 = un 5 % más rápido con el mismo tono.</summary>
    double Tempo { get; set; }

    /// <summary>Frames ya listos para sacar.</summary>
    int AvailableFrames { get; }

    void Put(ReadOnlySpan<float> stereo, int frames);

    /// <summary>Saca hasta <paramref name="frames"/> frames y devuelve cuántos sacó.</summary>
    int Receive(Span<float> stereo, int frames);

    /// <summary>Vacía todo, por ejemplo tras un salto (cue, búsqueda, sync).</summary>
    void Clear();
}
