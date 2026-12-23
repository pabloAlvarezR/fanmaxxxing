# FanMaxxxing 🌀❄

[English](README.md) · [Español](README.es.md)

**Enfriador post-vicio para Windows 10/11, libre y de código abierto.** Al terminar de jugar pone los ventiladores de CPU y GPU al 100 % unos minutos para sacar el calor residual. Después puede apagar, hibernar o suspender el PC, así tu hardware no se queda cociéndose toda la noche.

Además es un poco ridículo a propósito: memes actuales (FAAAH, 6 7, aura, la peace, frame-mogging…), un ventilador de 120 mm animado con anillo RGB que sigue tus temperaturas, partículas de nieve y viento, logros y rangos.

![Enfriando](docs/enfriando.png)

## Descargar e instalar

1. Entra en **[Releases](https://github.com/pabloAlvarezR/fanmaxxxing/releases/latest)**.
2. Descarga el instalador en tu idioma: `FanMaxxxing-x.y.z-Setup-es.msi` (español) o `…-en.msi` (inglés).
3. Ábrelo con doble clic. No hace falta nada más: .NET va incluido.

El instalador:
- instala en `C:\Program Files\FanMaxxxing`;
- instala (o actualiza) en silencio el driver de ventiladores **PawnIO**, que va dentro: no hay que descargar nada más;
- crea accesos en el menú Inicio (*FanMaxxxing*, *Enfriar y apagar*, *Enfriar ahora*, *Modo simulación*, *Léeme*) y dos en el escritorio;
- se desinstala desde **Configuración › Aplicaciones**. Al desinstalar cierra la app si está abierta (devolviendo antes los ventiladores a la normalidad) y borra sus tareas programadas y el vigía del atajo de teclado. Tus ajustes se quedan en `%LOCALAPPDATA%\FanMaxxxing`.

La app **busca actualizaciones al arrancar**. Si hay una Release nueva, aparece un aviso abajo con un botón **Actualizar** que descarga e instala el MSI nuevo.

> El instalador no está firmado digitalmente, así que Windows puede decir «Editor desconocido» o mostrar SmartScreen («Más información» → «Ejecutar de todas formas»).

## Cómo se usa

1. Abre **FanMaxxxing**, o *Enfriar y apagar* para empezar directamente. Pedirá permisos de administrador, porque hablar con los ventiladores los necesita. Para que no pregunte cada vez, activa en Ajustes «Abrir sin que Windows pregunte permisos».
2. La primera vez, elige **idioma**, si quieres **sonido** y si quieres el **atajo de teclado**.
3. Elige la **duración** (1, 2, 3 o 5 min, o **Personalizado** de 6 a 30 min) y qué hacer **al terminar**: nada, apagar, hibernar o suspender.
4. Pulsa **MAXXEAR**. Ventiladores al 100 %, Windows no se suspende a mitad y al acabar todo vuelve a automático.
5. Si elegiste apagar, hay una cuenta atrás cancelable: 5 s por defecto, ajustable de 3 a 120 s en ⚙ Ajustes › Apagado automático.

> **Primera vez en tu PC gaming:** abre ⚙ Ajustes y pulsa **«🧪 Probar 10 segundos»**. Si oyes el despegue, todo está bien.

Al cerrar la ventana pregunta si estás seguro y cierra la app del todo (sin icono en la bandeja).

### Atajo de teclado: enfriar sin abrir nada

Pulsa **Ctrl+Alt+F** cuando quieras, aunque FanMaxxxing esté cerrado: se abre y empieza a enfriar con lo último que elegiste (duración y qué hacer al terminar). Si ya está abierto empieza al momento; si ya está enfriando, solo sale delante. Un aviso te dice que ha sido el atajo, por si lo pulsaste sin querer.

- Para escuchar el atajo con la app cerrada, arranca con Windows un **vigía** mínimo (`FanMaxxxing.exe --hotkey-agent`): sin ventana ni icono en la bandeja, unos 6 MB de RAM. Lo verás en **Administrador de tareas › Inicio**.
- En la barra de título, la insignia **⌨ Ctrl+Alt+F** indica que está activo (amarilla si otra app ya usa esa combinación). Haz clic para cambiarlo.
- En **⚙ Ajustes › Atajo de teclado** puedes quitarlo o grabar otra combinación. Rechaza las que ya usa otra app y las Ctrl+Alt que con tu teclado escribirían un carácter con AltGr (Ctrl+Alt+E = € en español).
- Dos pulsaciones seguidas cuentan como una.

**Idiomas:** English, Español, Français, Deutsch, Italiano, Português, 简体中文. Cada uno tiene sus propios memes, no traducciones literales.

## Cómo controla los ventiladores

FanMaxxxing funciona solo: no hace falta ningún otro programa de ventiladores.

- **Ventiladores de placa base y GPU:** los mueve con [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0, incluido), que habla con el chip de ventiladores de la placa (ITE, Nuvoton, Fintek…) y con las gráficas NVIDIA/AMD.
- **Driver PawnIO** ([namazso/PawnIO](https://github.com/namazso/PawnIO), GPL-2.0): es lo que le deja llegar al chip de la placa y leer la temperatura de la CPU. El instalador oficial y firmado va dentro de FanMaxxxing: el MSI lo instala o actualiza en silencio y, si falta, la app ofrece instalarlo con un clic (⚙ Ajustes › Ventiladores). Antes de ejecutarlo comprueba su huella. Se queda aunque desinstales FanMaxxxing, porque lo usan otros programas. Más detalles en [`third_party/PawnIO`](third_party/PawnIO/README.md).
- Al empezar pone todos los ventiladores al **100 %** (lo reaplica cada 10 s por si la BIOS los recupera) y al terminar **los devuelve a la BIOS o al driver gráfico**.
- En Ajustes puedes desmarcar los que no quieras al máximo (p. ej. una bomba).
- Si hay otro programa de ventiladores abierto (FanControl, SpeedFan, Argus Monitor), avisa para que lo cierres: se pelearían por el mismo chip.

**Límites:** en la mayoría de portátiles y en algunos PCs de marca (Dell, HP, Lenovo…) los ventiladores los gobierna un firmware cerrado (el controlador embebido) que ninguna herramienta genérica puede mover. Ahí FanMaxxxing sigue leyendo temperaturas y controla el ventilador de la gráfica, si la hay.
- **Simulación:** `FanMaxxxing.exe --sim`. Temperaturas de mentira; nunca apaga el PC de verdad.

## Fiabilidad

- **Siempre vuelve a automático**, aunque canceles, haya un error o cierres la app.
- **Si la app muere a mitad**, al volver a abrirla devuelve los ventiladores a la BIOS.
- **Si Windows se apaga a mitad**, devuelve los ventiladores antes de cerrarse.
- **Sin fugas de memoria**: probado con 28 enfriamientos seguidos, con memoria, handles y objetos GDI/USER estables.
- Animaciones a 40 fps como máximo, para no calentar la GPU que queremos enfriar.

## Haz fork, modifícalo, tradúcelo

FanMaxxxing tiene **licencia MIT**: haz fork y cambia lo que quieras. Los pull requests son bienvenidos.

- **Compilar** (necesita el SDK de .NET 8): `powershell -ExecutionPolicy Bypass -File .\build-installer.ps1` genera el exe en `publish\` y los MSI en `dist\`. Los instaladores de versiones anteriores que haya en `dist\` van a la Papelera (con `-KeepOld` se conservan).
- **Añadir un idioma**:
  1. Copia `src/FanMaxxxing/Strings/en.json` a `<código>.json`.
  2. Traduce `strings` y escribe tus propios `memes`, `tags` y `ranks`.
  3. Regístralo en `Loc.Languages` (`Core/Loc.cs`).
  Las claves que falten salen en inglés.
- **Publicar versiones**:
  1. Sube `<Version>` en el `.csproj` y ejecuta el script.
  2. Crea una Release con etiqueta `vX.Y.Z` y adjunta los `.msi` con sufijo `-en` / `-es`.
  El comprobador de actualizaciones lee la última Release del repo indicado en `UpdateChecker.Repo`; en tu fork, cámbialo a `tu-usuario/tu-repo`. Solo funciona si el repositorio es **público**.

Más detalles (línea de comandos, estructura, problemas conocidos) en el [README en inglés](README.md).

## Licencia

[MIT](LICENSE). LibreHardwareMonitor tiene licencia MPL-2.0. El instalador de PawnIO incluido es GPL-2.0 y se redistribuye sin modificar (código fuente: [namazso/PawnIO](https://github.com/namazso/PawnIO)). Lista completa de componentes de terceros y sus licencias: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
