using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;

namespace DjApp.UI.ViewModels;

/// <summary>Crossfader, master, auriculares y si los beats de los dos decks van cuadrados.</summary>
public sealed class MixerViewModel(DjEngine engine) : ObservableObject
{
    /// <summary>Diferencia máxima entre beats para decir que están "en fase".</summary>
    public const double InPhaseMs = 12;

    private double _crossfader = engine.Mixer.Crossfader;
    /// <summary>0 = todo A, 1 = todo B. Se puede mover con el ratón; la mesa manda en cuanto lo tocas.</summary>
    public double Crossfader
    {
        get => _crossfader;
        set => Move(ref _crossfader, value, "mixer.crossfader");
    }

    // Master y cascos: igual que el crossfader, se mueven con el ratón y la mesa manda en cuanto los tocas.

    private double _masterGain = engine.Mixer.MasterGain;
    public double MasterGain { get => _masterGain; set => Move(ref _masterGain, value, "master.gain"); }

    private double _headMix = engine.Mixer.HeadMix;
    /// <summary>0 = solo lo marcado con PFL, 1 = solo el master.</summary>
    public double HeadMix { get => _headMix; set => Move(ref _headMix, value, "master.head_mix"); }

    private double _headGain = engine.Mixer.HeadGain;
    public double HeadGain { get => _headGain; set => Move(ref _headGain, value, "master.head_gain"); }

    private void Move(ref double field, double value, string control, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = Math.Clamp(value, 0, 1);
        Set(ref field, value, name);
        engine.Handle(ControlEvent.Fader(control, value)); // siempre: el motor puede ir por delante de lo último leído
    }

    private double _masterLevel;
    public double MasterLevel { get => _masterLevel; private set => Set(ref _masterLevel, value); }

    private string _phase = "";
    /// <summary>"en fase", "A adelantado 23 ms"… Vacío si no suenan los dos con BPM.</summary>
    public string Phase { get => _phase; private set => Set(ref _phase, value); }

    private bool _isInPhase;
    public bool IsInPhase { get => _isInPhase; private set => Set(ref _isInPhase, value); }

    private bool _hasPhase;
    public bool HasPhase { get => _hasPhase; private set => Set(ref _hasPhase, value); }

    public void Tick(double seconds, double masterPeak)
    {
        var m = engine.Mixer;
        Set(ref _crossfader, m.Crossfader, nameof(Crossfader));
        Set(ref _masterGain, m.MasterGain, nameof(MasterGain));
        Set(ref _headMix, m.HeadMix, nameof(HeadMix));
        Set(ref _headGain, m.HeadGain, nameof(HeadGain));
        MasterLevel = MeterMath.Smooth(MasterLevel, masterPeak, seconds);

        var (text, inPhase) = PhaseOf(m.DeckA.Status(), m.DeckB.Status());
        Phase = text ?? "";
        HasPhase = text is not null;
        IsInPhase = inPhase;
    }

    /// <summary>
    /// Compara dónde cae cada deck dentro de su beat. Devuelve null si no suenan los dos con BPM.
    /// </summary>
    public static (string? Text, bool InPhase) PhaseOf(DeckStatus a, DeckStatus b)
    {
        if (!a.IsPlaying || !b.IsPlaying || a.Beat is not { } beatA || b.Beat is not { } beatB ||
            a.EffectiveBpm is not { } bpmA || b.EffectiveBpm is not { } bpmB)
        {
            return (null, false);
        }
        if (Math.Abs(bpmA - bpmB) > 0.3) return ("tempos distintos", false);

        var diff = Frac(beatA) - Frac(beatB);
        if (diff >= 0.5) diff -= 1;
        if (diff < -0.5) diff += 1;
        var ms = diff * 60000 / bpmA;
        if (Math.Abs(ms) <= InPhaseMs) return ("en fase", true);
        return (ms > 0 ? $"A adelantado {ms:0} ms" : $"A atrasado {-ms:0} ms", false);
    }

    private static double Frac(double x) => x - Math.Floor(x);
}
