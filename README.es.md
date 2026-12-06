[English](README.md) | **Español**

# Launcher de mods para Stardew Valley

Launcher portable para Windows con perfiles de mods. Un solo `.exe`, en español e inglés.

**[Descargar la última versión](../../releases/latest)** · Al abrirse avisa de versiones nuevas y se actualiza con un clic.

- **Perfiles** de mods con **partidas separadas** y copias de seguridad, y un modo **sin mods** con las partidas de siempre.
- **Pasar partidas** entre perfiles y el juego original, quitando si quieres lo de los mods que el destino no tiene (*Smart*) o todo lo de mods (*Vanilla*).
- **Código de perfil**: un texto corto (ids de Nexus y, solo si no es la última, la versión) para que tus amigos tengan los mismos mods. O un `.zip` con los mods dentro.
- **Nexus Mods** en una ventana integrada: descargas con *Manual download* y se instala en el perfil. No usa la API ni pide claves.
- **SMAPI** incluido, con instalación en un clic, y configuración de Steam opcional y reversible.
- **Español e inglés**: usa el idioma de Windows y se cambia con un botón.

Instrucciones de uso en [LEEME.txt](LEEME.txt).

## Requisitos

Windows 10 u 11 de 64 bits y Stardew Valley 1.6.15 o superior de Steam. La ventana de Nexus necesita WebView2 (incluido en Windows 11 y en casi todos los Windows 10); si falta, se usa el navegador normal.

El `.exe` no está firmado: Windows puede pedir «Más información» > «Ejecutar de todas formas».

## Compilación

GitHub Actions compila cada cambio ([workflow](.github/workflows/build.yml)) desde este código y los componentes oficiales fijados por huella en `versions.json`; no hace falta el juego. Las versiones posteriores a la 1.3.0 se publican así y se pueden verificar con `gh attestation verify Launcher-Stardew.exe --repo andressj4/stardew-mod-launcher`.

## Licencia

[MIT](LICENSE). Cubre el código de este proyecto; los componentes de terceros incluidos conservan las suyas ([NOTICE.md](NOTICE.md)).

## Avisos

Proyecto de aficionado, sin relación con ConcernedApe, Nexus Mods ni Valve. Los mods son de sus autores y no se incluyen aquí. Componentes de terceros: [NOTICE.md](NOTICE.md).
