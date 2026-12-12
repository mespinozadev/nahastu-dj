# DjApp

App de DJ propia en .NET 10 que reemplaza a Serato con la Numark Party Mix.

- **Fase 1**: conexión con la mesa por MIDI (controles y LEDs).
- **Fase 2**: dos decks que suenan, mezclados desde la mesa. ← ya puedes pinchar
- Fase 3 (auriculares) va incluida si tu tarjeta tiene 4 canales, como la de la Party Mix.
- **Fase 4**: BPM al cargar, botón Sync y keylock.
- **Fase 5**: biblioteca con etiquetas, búsqueda, crates, cola de "siguientes", sugerencias, y BPM, tonalidad y cue
  guardados en SQLite.
- **Fase 6**: interfaz con ventana (Avalonia) y tres vistas para elegir: cabina clásica, ondas verticales y modo
  escenario.

## Requisitos

- Windows 10 u 11
- SDK de .NET 10
- **Serato cerrado**: Windows solo deja que un programa use la mesa a la vez

## Pinchar

Con ventana (fase 6):

```powershell
dotnet run --project src/DjApp.App -- --music "D:\Musica\Latino"
```

Sin ventana, en la consola (útil para diagnosticar):

```powershell
dotnet run --project src/DjApp.Player -- --music "D:\Musica\Latino"
```

Sin `--music` usa tu carpeta Música. La mesa funciona sin configurar nada: trae el mapa de fábrica
de la Party Mix (tomado del mapeo de código abierto de Mixxx).

| En la mesa | Qué hace |
| --- | --- |
| Encoder del navegador | Elegir pista |
| Pulsar el encoder | Cambiar de vista: Biblioteca → Siguientes → Sugeridas → cada crate |
| Mantener el encoder pulsado + girar | Saltar de 10 en 10 |
| LOAD de cada deck | Cargar la pista elegida. Con el deck sonando, la manda a "Siguientes" |
| Play | Play / pausa |
| Cue | Sonando: vuelve al cue y pausa. Parado: marca el cue y lo previsualiza mientras lo mantienes |
| Jog | Sonando: acelera o frena para cuadrar. Parado: busca dentro de la pista |
| Scratch | Activa el modo scratch del jog |
| Pitch | Velocidad ±8 % (cámbialo con `--pitch-range 16`; si va al revés, `--invert-pitch`) |
| Volumen, ganancia, agudos, graves | Por canal |
| Crossfader, master | Mezcla general |
| Botón de auriculares (PFL) | Manda ese deck a los cascos; la perilla de mezcla cue/master y la de volumen de cascos funcionan |
| Sync | Pulsar: iguala el tempo con el otro deck y cuadra el beat; lo sigue mientras dure. Otra vez (o mover el pitch) lo quita |
| Mantener Sync + girar jog | Mueve la rejilla de beats (2 ms por paso) cuando la detección cae un poco antes o después |
| Pad 1 | Keylock: cambiar la velocidad sin cambiar el tono (LED encendido = activo) |
| Pad 2 / Pad 3 | BPM ÷2 / ×2 cuando la detección cogió la mitad o el doble |
| Pad 4 | Pone un beat de la rejilla justo donde está sonando |

El BPM se calcula solo al cargar la pista (unos 0,2 s) y se muestra entre 80 y 160: una salsa a 180 sale a 90.
Si tu música va en otro rango, cámbialo con `--bpm-min 70` (70-140). Al quitar el sync la velocidad no salta:
se queda fija hasta que el fader de pitch pasa por ella.

### Interfaz: tres vistas

| Vista | Para qué |
| --- | --- |
| **A · Cabina clásica** (F1) | Ondas de los dos decks apiladas arriba para ver si los beats cuadran; deck A, mezclador y deck B; biblioteca en tabla abajo |
| **B · Ondas verticales** (F2) | Ondas en vertical entre los decks; datos grandes por deck y biblioteca grande a la derecha, cómoda con el encoder |
| **C · Modo escenario** (F3) | BPM y tiempo restante enormes, aviso rojo cuando quedan 30 s y las tres pistas que mejor casan para seguir |

Cambia de vista con los botones **A · B · C** de arriba a la derecha, con F1 · F2 · F3 o con `V`; la app arranca en
la última que usaste (o elige con `--view a`, `--view b`, `--view c`). Todo lo de la mesa sigue igual, y los botones
de la pantalla hacen lo mismo que los de la mesa. El crossfader de la pantalla se puede arrastrar; los demás faders
y perillas solo muestran dónde está el de la mesa. Las ondas se estiran con el pitch: con los dos decks al mismo BPM
los beats caen a la misma distancia y el aviso "en fase" dice si están cuadrados (o cuántos ms se adelanta A).

**Arrastrar y soltar**: arrastra una pista de la biblioteca (o una tarjeta de sugerencias de la vista C) sobre un
deck para cargarla, en las tres vistas. También vale un archivo de audio arrastrado desde el Explorador de Windows:
se añade a la biblioteca con sus etiquetas. El deck se ilumina al pasar por encima; si está sonando se pone en rojo
y no carga nada, como LOAD. Si arrastrar desde el Explorador no hace nada, comprueba que no arrancaste la app como
administrador (Windows bloquea soltar de una ventana normal en una elevada). Cada arrastre queda apuntado en
`%LOCALAPPDATA%\Nahastu\arrastrar.log`.

En la ventana valen las mismas teclas que en la consola (`↑↓`, `←/→`, `1/2`, `Q/W`, `K/L`, `/`, `Tab`, `S`, `+`,
`Supr`). Para buscar, `/` o `Ctrl+F`; `Esc` quita la búsqueda.

### Biblioteca

La primera vez escanea tu música en segundo plano (puedes ir pinchando mientras) y lee las etiquetas; las veces
siguientes solo mira los archivos nuevos o cambiados. Todo se guarda en `%LOCALAPPDATA%\Nahastu\biblioteca.db`
(otra ruta con `--db archivo.db`; `--db no` para no guardar nada): el BPM, la rejilla, la tonalidad y el cue de
cada pista se calculan una sola vez, y los ajustes de rejilla a mano se recuerdan. Varias carpetas: repite `--music`.

| En el teclado | Qué hace |
| --- | --- |
| `/` | Buscar al vuelo. Palabras sueltas (sin tildes ni mayúsculas) y filtros: `bpm:95`, `bpm:90-100`, `genero:salsa`, `artista:"grupo niche"`, `tono:8A`, `tono:8A+` (las que casan con 8A), `año:1998`. Enter deja la búsqueda, Esc la quita |
| `Tab` | Cambiar de vista (como pulsar el encoder) |
| `S` | Cambiar el orden: título, artista, BPM, tonalidad, género, recientes |
| `+` | Añadir la pista a "Siguientes" |
| `<` / `>` | Subir o bajar la pista en "Siguientes" |
| `C` | Añadir la pista a un crate (escribe el nombre; si no existe, se crea) |
| `Supr` | Quitarla de "Siguientes" o del crate que estás viendo |

**Sugeridas** muestra las pistas que casan con lo que suena (tempo a menos de un 8 %, contando el doble y la mitad,
y tonalidad compatible en la rueda Camelot); lo que ya pinchaste en la sesión sale en gris y al final. La tonalidad
se lee de las etiquetas si la traen (Serato, Mixed In Key) o se calcula al cargar la pista.

Al arrancar, mueve una vez cada fader y perilla: la mesa no avisa de su posición hasta que los tocas.

Opciones: `--audio "texto"` elige la tarjeta, `--latency 20` baja la latencia, `--keylock` arranca con keylock
en los dos decks, `--devices` lista tarjetas y MIDI. En el teclado: `Q`/`W` sync de A/B y `K`/`L` keylock de A/B.

## Estructura

| Proyecto | Qué hace |
| --- | --- |
| `src/DjApp.Core` | Sin dependencias. MIDI y mapeos, decks, EQ, mezclador, BPM, tonalidad y sync, biblioteca (búsqueda, crates, cola, sugerencias) y `DjEngine` |
| `src/DjApp.Midi` | Conexión MIDI con Windows (winmm), con reconexión automática |
| `src/DjApp.Library` | Biblioteca guardada en SQLite y lectura de etiquetas con TagLib# |
| `src/DjApp.Audio` | Decodificación (MP3, WAV, FLAC…) y salida WASAPI con NAudio; keylock con SoundTouch.Net |
| `src/DjApp.UI` | Interfaz Avalonia: controles (ondas, medidores, crossfader…), ViewModels y las tres vistas |
| `src/DjApp.App` | La app con ventana (`Nahastu.exe`): arranca mesa, audio y biblioteca y abre la interfaz |
| `src/DjApp.Player` | La app de consola con los dos decks y la biblioteca |
| `tools/DjApp.MidiLab` | Diagnóstico de la mesa: `list`, `monitor`, `leds`, `learn` |
| `tests/DjApp.Core.Tests` | Pruebas del núcleo (`dotnet test`) |
| `tests/DjApp.UI.Tests` | Pruebas de los ViewModels y de las tres vistas dibujadas sin pantalla |

## Siguientes fases

Elegir la vista principal tras probar las tres con la mesa; después, los extras (hot cues, loops, efectos, grabar).

El plan completo, con lo que ya está hecho y lo que falta en cada fase, está en [docs/PLAN.md](docs/PLAN.md).
