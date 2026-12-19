# Plan de DjApp

Hoja de ruta de la app: una app de escritorio propia en .NET 10 que reemplaza a Serato y se controla con la
Numark Party Mix. Viene del documento [Plan app DJ en .NET](https://claude.ai/artifact/SET4xwoskXJYvhW4F78qpT)
y aquí se marca qué hay ya en el código. Estado a 11-12-2026.

**Meta actual:** terminar la app funcionando con la mesa. Los extras y las luces quedan para después.

Leyenda: `[x]` hecho · `[~]` parcial (la nota dice qué falta) · `[ ]` pendiente.

## Stack

| Pieza | En el plan | En el código hoy |
| --- | --- | --- |
| Lenguaje y runtime | C# sobre .NET 10 (LTS) | Igual |
| Interfaz | Avalonia | Consola (`DjApp.Player`); Avalonia llega en la fase 6 |
| Audio | NAudio (WASAPI; ASIO opcional) | NAudio 2.2.1 con WASAPI compartido (`DjApp.Audio`) |
| MIDI | NAudio.Midi o DryWetMIDI | winmm.dll directo, sin paquetes (`DjApp.Midi`) |
| Decodificación | MP3, WAV, FLAC con NAudio / Media Foundation | Igual (`NAudioTrackDecoder`) |
| Tempo y keylock | SoundTouch | SoundTouch.Net 2.3.2 (port a C#, LGPL) para el keylock; BPM con detector propio (`BeatDetector`) |
| Biblioteca | SQLite con EF Core | SQLite con Microsoft.Data.Sqlite (sin EF: arranca más rápido y basta con 4 tablas) y etiquetas con TagLib# 2.3 (`DjApp.Library`) |

La mesa habla **MIDI**: solo manda mensajes de control (fader movido, botón pulsado), no audio. La música son
tus archivos, que lee y reproduce el motor de audio.

## Fase 1: conexión con la mesa

La app detecta la Party Mix y entiende cada control. `tools/DjApp.MidiLab` es la pantalla de pruebas.

- [x] Listar dispositivos MIDI y conectar automáticamente a la Party Mix
- [x] Capturar los mensajes de cada control y documentarlos en un mapa (`MidiLab monitor` y `learn`)
- [x] Mapear play, cue, sync, pads, pitch, volumen, crossfader y jog wheels: todos mapeados; sync funciona y los pads hacen de keylock y ajuste de rejilla hasta que lleguen los hot cues
- [x] Enviar mensajes de vuelta para encender los LEDs (play, cue, PFL, scratch)
- [x] Guardar el mapeo en un JSON editable (`MidiLab learn` + `--map`); el mapa de fábrica va en `PartyMixDefaults`
- [x] Reconectar si se desenchufa el USB

## Fase 2: motor de audio

Dos decks que suenan a la vez y se mezclan desde la mesa. Ya se puede pinchar.

- [x] Cargar un MP3, WAV o FLAC en cada deck (encoder + LOAD)
- [x] Play, pausa y cue estilo CDJ
- [~] Volumen por canal y crossfader: hechos; la curva del crossfader es fija, falta hacerla configurable
- [x] Mezclar ambos decks en un único bus de salida
- [~] Latencia de menos de 20 ms: por defecto 30 ms; se puede bajar con `--latency 20`, sin medir aún de punta a punta
- [x] Jog wheel: búsqueda/scratch con el deck parado o en modo scratch, nudge con el deck sonando
- [x] Audio en un hilo aparte (callback WASAPI; la carga de pistas es asíncrona)

## Fase 3: pre-escucha por auriculares

Escuchar un deck por los cascos mientras el otro suena por los altavoces.

- [x] Detectar las salidas de audio disponibles (`--devices`)
- [~] Master a una salida y pre-escucha a otra: funciona con una tarjeta de 4 canales (master 1-2, cascos 3-4); falta poder usar dos tarjetas distintas
- [x] Botones de PFL de cada canal
- [x] Mezcla cue/master y volumen de auriculares

Pregunta abierta: confirmar qué salidas ofrece la Party Mix al conectarla (`--devices`). Si no aparece como
tarjeta de 4 canales, hace falta la opción de dos tarjetas.

## Fase 4: tempo, BPM y sincronización

Igualar la velocidad de dos canciones sin que cambie el tono, clave para encadenar cumbia, salsa y bachata.

- [x] Fader de pitch con rangos de ±8 %, ±16 % y ±50 % (`--pitch-range`, `--invert-pitch`)
- [~] Detección de BPM al cargar la pista y rejilla de beats: hecha (`BeatDetector`, rango 80-160 cambiable con `--bpm-min`); falta probarla con tu música real y rejillas variables para salsa en vivo con tempo que se mueve
- [x] Botón Sync: iguala tempo y alinea el beat con el otro deck; el deck sigue al otro mientras dure el sync, y al soltarlo el pitch no salta
- [x] Keylock con SoundTouch: cambiar velocidad sin cambiar el tono (pad 1, `--keylock`, teclas K/L)
- [x] Ajuste manual de la rejilla cuando la detección falle: mantener Sync + jog mueve la rejilla, pads 2/3 = BPM ÷2/×2, pad 4 = beat aquí

## Fase 5: biblioteca musical

Encontrar la siguiente canción en segundos, filtrando por género, BPM o tonalidad.

- [x] Escanear carpetas de música (`--music`, se puede repetir) y leer etiquetas con TagLib# (título, artista, álbum,
  género, año, BPM y tonalidad que ya traigan, también los de Serato). El escaneo va en segundo plano y la segunda
  vez solo abre los archivos nuevos o cambiados
- [x] Guardar BPM, rejilla, tonalidad, cue y reproducciones en SQLite (`%LOCALAPPDATA%\Nahastu\biblioteca.db`):
  la segunda carga de una pista no se analiza. Los ajustes de rejilla a mano también se guardan
- [~] Tonalidad: se lee de las etiquetas o se calcula al cargar (`KeyDetector`, croma + perfiles de Krumhansl) y se
  muestra en Camelot (8A, 8B…); falta comprobar cuánto acierta con tu música real
- [x] Búsqueda instantánea y filtros por género, BPM y tonalidad (`/` en el teclado: `bpm:90-100`, `genero:salsa`,
  `tono:8A+` = compatibles…), sin tildes ni mayúsculas, y orden por título, artista, BPM, tonalidad, género o recientes
- [x] Listas de reproducción (crates) y una cola de "siguientes", guardadas entre sesiones
- [x] Vista de sugeridas: pistas que casan en tempo (±8 %, con doble y mitad) y tonalidad con lo que suena; lo ya
  pinchado en la sesión va al final. Es la base de la lista de "siguientes" del modo escenario de la fase 6
- [x] Navegar la biblioteca y cargar pistas con el encoder y los botones de la mesa: pulsar el encoder cambia de
  vista, pulsado + girar salta de 10 en 10, LOAD con el deck sonando manda la pista a "siguientes"

## Fase 6: interfaz

Una pantalla clara para pinchar en directo, legible de un vistazo y con la cabina a oscuras. La app con ventana
es `src/DjApp.App` (sale como `Nahastu.exe`); la de consola (`DjApp.Player`) se queda para diagnóstico.

- [x] Dos decks con título, artista, BPM, tiempo restante y estado (play, cue, sync, keylock, PFL)
- [x] Forma de onda completa de cada pista y ampliada con desplazamiento en vivo (los graves más brillantes: el bombo)
- [x] Formas de onda de ambos decks apiladas para ver si los beats coinciden, con aviso "en fase" o cuántos ms se van
- [x] Medidores de nivel por canal (antes del fader, para ajustar la ganancia) y del master
- [x] Tema oscuro y aviso visual al quedar poco tiempo en la pista (30 s: borde rojo que parpadea y "TERMINA")

### Tres vistas para probar

Se implementan las tres maquetas de la [propuesta de interfaz](https://claude.ai/artifact/Rp9gNuNGiRwCfwsNEyZkZ8)
y, tras probarlas con la mesa, se decide cuál queda como principal. Las tres comparten piezas y solo cambia
cómo se colocan, así que añadir una vista cuesta poco.

| Vista | Idea |
| --- | --- |
| A · Cabina clásica | Ondas apiladas en horizontal arriba; deck A, mezclador y deck B en el centro; biblioteca abajo |
| B · Ondas verticales | Ondas en vertical entre los dos decks; biblioteca grande a la derecha, pensada para el encoder |
| C · Modo escenario | BPM y tiempo restante gigantes, aviso de fin de pista y siguientes pistas compatibles; sin biblioteca completa |

Colores comunes: deck A azul, deck B naranja; números en letra monoespaciada.

- [x] Piezas compartidas en Avalonia 12: control de forma de onda (horizontal o vertical), vista de la pista entera,
      medidores de nivel, crossfader (se puede arrastrar), perillas, faders, luces de beat, pads y tabla de biblioteca
- [x] ViewModels de deck, mezclador y biblioteca que leen de `DjEngine` y le mandan comandos (los botones hacen lo
      mismo que la mesa, también guardar la rejilla y el cue)
- [x] Vista A (la primera, para probar con la mesa)
- [x] Vista B
- [x] Vista C
- [x] Selector de vista en vivo (botones A · B · C arriba a la derecha, F1 · F2 · F3, o `--view b`); la app recuerda la
      última en `%LOCALAPPDATA%\Nahastu\interfaz.json`
- [x] Arrastrar y soltar pistas sobre los decks (desde la biblioteca, las sugerencias o el Explorador de Windows)
- [ ] Probar las tres pinchando y elegir la principal

Capturas (sesión de prueba, sin la mesa): [A](capturas/fase6-a-cabina.png) · [B](capturas/fase6-b-ondas.png) ·
[C](capturas/fase6-c-escenario.png).

Las ondas y el BPM dependen de la fase 4; la búsqueda y los filtros de la biblioteca, de la fase 5.

### Tres vistas para probar

Se implementan las tres maquetas de la [propuesta de interfaz](https://claude.ai/artifact/Rp9gNuNGiRwCfwsNEyZkZ8)
y, tras probarlas con la mesa, se decide cuál queda como principal. Las tres comparten piezas y solo cambia
cómo se colocan, así que añadir una vista cuesta poco.

| Vista | Idea |
| --- | --- |
| A · Cabina clásica | Ondas apiladas en horizontal arriba; deck A, mezclador y deck B en el centro; biblioteca abajo |
| B · Ondas verticales | Ondas en vertical entre los dos decks; biblioteca grande a la derecha, pensada para el encoder |
| C · Modo escenario | BPM y tiempo restante gigantes, aviso de fin de pista y siguientes pistas compatibles; sin biblioteca completa |

Colores comunes: deck A azul, deck B naranja; números en letra monoespaciada.

- [ ] Piezas compartidas en Avalonia: control de forma de onda (horizontal o vertical), medidores de nivel,
      crossfader, pads y tabla de biblioteca
- [ ] ViewModels de deck, mezclador y biblioteca que leen de `DjEngine` y le mandan comandos
- [ ] Vista A (la primera, para probar con la mesa)
- [ ] Vista B
- [ ] Vista C
- [ ] Selector de vista en vivo (atajo de teclado y ajustes); la app recuerda la última
- [ ] Probar las tres pinchando y elegir la principal

Las ondas y el BPM dependen de la fase 4; la búsqueda y los filtros de la biblioteca, de la fase 5.

## Futuro: extras

Para cuando la app con la mesa esté terminada.

- [ ] Hot cues en los pads, guardados por pista (hoy los pads hacen keylock y ajuste de rejilla; habrá que moverlos a un modo de pads)
- [ ] Loops automáticos de 1, 2, 4 y 8 beats
- [ ] Efectos: filtro, eco y reverb, controlados desde la mesa
- [~] EQ por canal: agudos y graves ya funcionan (los dos que tiene la mesa); falta el medio si se quiere EQ de tres bandas
- [ ] Grabar la sesión completa a WAV o MP3
- [ ] Control de las luces de la mesa al ritmo del beat

## Futuro: sistema de luces barato

La opción más barata es una tira LED direccionable con WLED; DMX queda como alternativa para focos de escenario.

| Opción | Qué necesitas | Coste orientativo | Cómo la controla la app |
| --- | --- | --- | --- |
| **WLED (recomendada)** | Tira WS2812B de 5 V, controlador ESP32 con WLED (hay modelos con micrófono, como Gledopto o SMLIGHT) y fuente de 5 V | Lo más barato; precios por confirmar | Por WiFi: órdenes JSON/HTTP y color en tiempo real por UDP, DDP o Art-Net |
| DMX | Focos PAR LED con DMX, cable DMX e interfaz USB-DMX | Interfaz desde unos 7–12 € (clónicas Open DMX) o unos 55 € (Eurolite USB-DMX512) | Por USB: la app escribe los 512 canales DMX |

Con WLED, si la app no está conectada, el controlador con micrófono sigue el ritmo solo; con la app puede ir
sincronizado al BPM real de cada deck.

- [ ] Elegir longitud de tira y dónde va (frente de la cabina, detrás del DJ)
- [ ] Montar ESP32 + tira con WLED y probar efectos desde el móvil
- [ ] Añadir a la app un módulo de luces que envíe color y golpes de beat por UDP

Fuentes: [WLED en ESP32 (DroneBot Workshop)](https://dronebotworkshop.com/wled/) ·
[WLED Sound Reactive](https://github.com/atuline/WLED) ·
[Controladores WLED (Domadoo)](https://www.domadoo.fr/es/1304-controlador-ws2812b) ·
[Eurolite USB-DMX512 (Kirstein)](https://www.kirstein.de/es/Directo-y-Estudio/Iluminacion/Accesorios-de-iluminacion/Interfaz-Eurolite-USB-DMX512-Adaptador-De-Actualizacion.html) ·
[Interfaces USB-DMX (Alibaba)](https://spanish.alibaba.com/f/usb-dmx-interface.html)

## Arquitectura

Un núcleo central (`DjEngine` en `DjApp.Core`) guarda el estado de los decks; la mesa, la interfaz y el motor
de audio solo le envían comandos o leen de él. Así la app funciona igual con la mesa o con ratón.

```
Party Mix ⇄ DjApp.Midi (controles → app, LEDs → mesa)
                 │
                 ▼
            DjApp.Core: DjEngine ─ Deck A / Deck B ─ Mixer ─ TrackLibrary ─ DjApp.Library (SQLite, TagLib#)
                 │                                   │
     DjApp.App (ventana, DjApp.UI)        DjApp.Audio (WASAPI) → master y auriculares
     DjApp.Player (consola)
                                                     ▲
                                           tus archivos MP3/WAV/FLAC
```

## Siguiente paso

Probar las tres vistas de la fase 6 pinchando con la mesa y elegir la principal (o mezclar lo mejor de cada una).
Siguen pendientes: probar las fases 4 y 5 con música real (BPM y tonalidad en cumbia, salsa y bachata, keylock,
escaneo de toda tu música) y, de las fases 1–3, confirmar las salidas de la Party Mix y medir la latencia real.
