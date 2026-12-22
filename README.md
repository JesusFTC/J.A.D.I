# J.A.D.I — Just Another Dynamic Island

Una isla dinámica para Windows, con animaciones suaves estilo macOS.

## Qué hace

- **Detecta lo que suena**: Spotify, YouTube/navegadores, VLC, Reproductor multimedia… (usa las sesiones de medios de Windows). Si suena algo sin información (un juego, por ejemplo), muestra "Reproduciendo audio".
- **Píldora compacta**: portada + ecualizador que sigue el audio real. Sin nada sonando, muestra la hora de forma discreta.
- **Vista expandida** al pasar el ratón, con tres pestañas:
  - **Música**: portada, título, artista, controles, barra de progreso (clic para saltar) y volumen.
  - **Mezclador**: volumen general y por aplicación en barras verticales, como el mezclador de Windows.
  - **Ajustes**: estilo, brillo, iniciar con Windows, ocultar en pantalla completa y salir.
- **Estilos**:
  - **Aurora**: isla flotante con un brillo suave del color de la portada (intensidad regulable).
  - **Notch**: pegada al borde superior de la pantalla, como el notch de un Mac.
- **Notificaciones**: muestra en la isla las de WhatsApp, Discord, Instagram, Telegram, navegadores… con la foto del remitente cuando viene. Clic para abrir la app (o el chat/sitio exacto si la notificación lo indica).
- **Batería** en la píldora (en portátiles): verde cargando, roja con 20% o menos.
- **Estilos** Aurora, Notch y Minimal (vista de reproducción al estilo iPhone, sin pestañas).
- **Actualizaciones**: Ajustes > Actualizaciones > Buscar descarga e instala la última release de GitHub y reinicia la isla.
- **Timer / Pomodoro**: pestaña Timer con 5, 10, 25 y 45 min; la cuenta atrás se ve en la píldora y avisa al terminar.
- **Bandeja de archivos**: arrastra archivos a la isla para guardarlos y sácalos arrastrando cuando los necesites.
- **Micrófono y cámara**: puntito naranja (micrófono) o verde (cámara) en la píldora mientras alguna app los usa.
- **Brillo** (portátiles): control en el Mezclador y aviso al cambiarlo con las teclas.
- **Aviso al enchufar el cargador** con el porcentaje de batería.
- **Aviso de actualizaciones**: punto azul en el engranaje cuando hay una versión nueva.
- **No tapa las pestañas**: con una ventana maximizada, la isla se esconde y deja una rayita arriba; lleva el ratón al borde superior, en el centro, para abrirla. Se puede desactivar en Ajustes.
- **Aviso de volumen** al cambiarlo con el teclado.
- **Auriculares Bluetooth**: al conectarlos muestra su nombre y la batería (si Windows la conoce).
- **Atajo de teclado**: Ctrl + Alt + J abre y cierra la isla.
- **Modo concentración**: botón de la luna en la pestaña Timer (o clic derecho > Concentración) para silenciar las notificaciones cuando quieras; también se activa solo con el timer. Al terminar te dice cuántas llegaron.
- **Aleatorio y repetir** en Música (si la app lo permite, como Spotify).
- **Aviso de Bloq Mayús** al activarlo o desactivarlo.
- **Historial del portapapeles** en la Bandeja: lo último que copiaste (texto e imágenes), solo en memoria. Clic para volver a copiar o arrástralo donde lo quieras pegar.
- **Clima** junto al calendario: escribe tu ciudad en Ajustes (usa Open-Meteo, sin cuenta).
- **Aviso de capturas**: al hacer Win + Mayús + S la captura aparece en la isla; clic para abrirla o arrástrala a un chat.
- **Silenciar micrófono**: Ctrl + Alt + M o el botón en el Mezclador; el punto del micrófono se vuelve rojo.
- **Lanzador de apps** en la Bandeja → Apps: arrastra accesos directos y ábrelos con un clic.
- **Color de acento** propio en Ajustes (o automático según la portada).
- **Ecualizador** (bajos, medios y agudos) en el Mezclador, con presets. Usa [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (gratis): J.A.D.I solo añade una línea a su configuración y la quita al apagarlo. Activa tus auriculares o altavoces en el configurador de Equalizer APO.
- **Velocidad de internet** en la píldora (bajada y subida), solo mientras descargas algo.
- **Descargas del navegador** (Chrome, Edge, Brave, Opera, Firefox): barrita en la píldora mientras bajan y aviso al terminar (clic para ver el archivo). Las copias de archivos de Windows no se pueden detectar.
- **Pestaña Más** (icono de nota junto al engranaje):
  - **Nota** rápida que se guarda sola.
  - **Recordatorios** en lenguaje natural: "llamar a mamá en 20 min", "pagar la luz a las 18:30", "mañana a las 9 dentista".
  - **Sistema**: uso de CPU y RAM; en tarjetas NVIDIA, también uso, temperatura y memoria de la GPU.
  - **Modo noche**: tono cálido en toda la pantalla con intensidad ajustable (también con clic derecho > Modo noche).
- Se asoma unos segundos al cambiar de canción.
- Se oculta en juegos y apps a pantalla completa (se puede desactivar en Ajustes).
- Arranca sola con Windows (se puede desactivar en Ajustes).

## Instalar (portable)

1. Descarga `JADI.exe` desde [Releases](../../releases/latest).
2. Ponlo en una carpeta fija (por ejemplo `Documentos\JADI`) y ábrelo.

No necesita instalar nada más: el `.exe` incluye .NET. Requiere Windows 10 (2004) o Windows 11.

> La primera vez se registra para iniciar con Windows desde la ruta donde esté el `.exe`. Si lo mueves, ábrelo una vez desde la nueva ubicación.

Clic derecho sobre la isla → **Ajustes** o **Salir**.

## Compilar

Requiere el SDK de .NET 10.

```powershell
dotnet run --project DynamicIsland
```

Versión portable (un solo `.exe`):

```powershell
dotnet publish DynamicIsland -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

## Cómo funciona

- `MediaService.cs`: lee la sesión de medios activa (`Windows.Media.Control`), priorizando la que suena y Spotify.
- `AudioService.cs`: pico de audio, volumen maestro y sesiones por app (Core Audio vía NAudio).
- `Spring.cs`: animaciones con resortes amortiguados (interrumpibles, como en macOS).
- `MainWindow.xaml(.cs)`: la isla, sus vistas y el bucle de animación.
