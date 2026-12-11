# DjApp

App de DJ propia en .NET 10 que reemplaza a Serato con la Numark Party Mix.

- **Fase 1**: conexión con la mesa por MIDI (controles y LEDs).
- **Fase 2**: dos decks que suenan, mezclados desde la mesa. ← ya puedes pinchar
- Fase 3 (auriculares) va incluida si tu tarjeta tiene 4 canales, como la de la Party Mix.

## Requisitos

- Windows 10 u 11
- SDK de .NET 10
- **Serato cerrado**: Windows solo deja que un programa use la mesa a la vez

## Pinchar

```powershell
dotnet run --project src/DjApp.Player -- --music "D:\Musica\Latino"
```

Sin `--music` usa tu carpeta Música. La mesa funciona sin configurar nada: trae el mapa de fábrica
de la Party Mix (tomado del mapeo de código abierto de Mixxx).

| En la mesa | Qué hace |
| --- | --- |
| Encoder del navegador | Elegir pista |
| LOAD de cada deck | Cargar la pista elegida (solo con el deck parado) |
| Play | Play / pausa |
| Cue | Sonando: vuelve al cue y pausa. Parado: marca el cue y lo previsualiza mientras lo mantienes |
| Jog | Sonando: acelera o frena para cuadrar. Parado: busca dentro de la pista |
| Scratch | Activa el modo scratch del jog |
| Pitch | Velocidad ±8 % (cámbialo con `--pitch-range 16`; si va al revés, `--invert-pitch`) |
| Volumen, ganancia, agudos, graves | Por canal |
| Crossfader, master | Mezcla general |
| Botón de auriculares (PFL) | Manda ese deck a los cascos; la perilla de mezcla cue/master y la de volumen de cascos funcionan |

Al arrancar, mueve una vez cada fader y perilla: la mesa no avisa de su posición hasta que los tocas.

Opciones: `--audio "texto"` elige la tarjeta, `--latency 20` baja la latencia, `--devices` lista tarjetas y MIDI.

## Estructura

| Proyecto | Qué hace |
| --- | --- |
| `src/DjApp.Core` | Sin dependencias. MIDI y mapeos, decks, EQ, mezclador, biblioteca y `DjEngine` |
| `src/DjApp.Midi` | Conexión MIDI con Windows (winmm), con reconexión automática |
| `src/DjApp.Audio` | Decodificación (MP3, WAV, FLAC…) y salida WASAPI con NAudio |
| `src/DjApp.Player` | La app: pantalla de consola con los dos decks y la biblioteca |
| `tools/DjApp.MidiLab` | Diagnóstico de la mesa: `list`, `monitor`, `leds`, `learn` |
| `tests/DjApp.Core.Tests` | Pruebas del núcleo (`dotnet test`) |

## Siguientes fases

4. BPM, sync y keylock · 5. Biblioteca con búsqueda · 6. Interfaz Avalonia con formas de onda

El plan completo, con lo que ya está hecho y lo que falta en cada fase, está en [docs/PLAN.md](docs/PLAN.md).
