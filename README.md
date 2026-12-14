# Unity Offline Localization

Traduce juegos de Unity del **inglés al español latino** *antes* de jugar, para que los textos aparezcan traducidos al instante, sin internet y sin demoras.

**Autor:** Chris Vazquez ([@TheChrisVazquez](https://github.com/TheChrisVazquez))

> **Estado: v0.0.5 (versión preliminar) · solo Windows.** Un solo programa con ventana (`UnityOfflineLocalization.exe`). La instalación automática de XUnity llegará en próximas versiones. Ver [PLAN.md](PLAN.md).

## ¿Cómo funciona?

[XUnity.AutoTranslator](https://github.com/bbepis/XUnity.AutoTranslator) traduce los juegos mientras juegas: cada texto nuevo se envía a Google y aparece traducido unos segundos después. Esta herramienta hace la traducción **por adelantado**:

```
 Esta herramienta (antes de jugar)                 El juego (al jugar)
 ┌──────────┐   ┌────────────┐   ┌───────────┐      ┌──────────────────────────┐
 │ EXTRAER  │ → │ TRADUCIR   │ → │ APLICAR   │  →   │ XUnity lee el archivo y  │
 │ textos   │   │ Google     │   │ escribe   │      │ cambia cada texto al     │
 │ del juego│   │ (gratis)   │   │ _Offline  │      │ instante, sin internet   │
 └──────────┘   └────────────┘   └───────────┘      └──────────────────────────┘
```

1. **Extraer:** lee los archivos del juego (escenas y código) y saca los textos que ve el jugador, descartando logs y nombres internos.
2. **Traducir:** los envía a Google Translate (versión gratis) en lotes, protege las etiquetas (`<color>`, `{0}`…) y corrige el resultado a español latino (tuteo, vocabulario, nombres propios).
3. **Aplicar:** genera el archivo de traducciones de XUnity y lo deja en modo offline.

## Requisitos

- **Solo Windows** por ahora: Windows 10 u 11 (usa .NET Framework 4.8, que ya viene instalado). Linux y macOS no están soportados todavía.
- Un juego de Unity **Mono**: dentro de la carpeta del juego debe existir `<Juego>_Data\Managed\Assembly-CSharp.dll`. Los juegos **IL2CPP** (con `GameAssembly.dll`) todavía no son compatibles.
- **XUnity.AutoTranslator** instalado en el juego (paso 1). Probado con la versión **5.6.4** (ReiPatcher).
- Internet solo durante la traducción. Para jugar no hace falta.

## Instrucciones

### 1. Instalar XUnity.AutoTranslator en el juego (solo la primera vez)

1. Descarga **XUnity.AutoTranslator-ReiPatcher 5.6.4** desde su [release 5.6.4](https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.4) (archivo `XUnity.AutoTranslator-ReiPatcher-5.6.4.zip`).
2. Copia `SetupReiPatcherAndAutoTranslator.exe` a la carpeta del juego (donde está el `.exe` del juego) y ejecútalo.
3. Abre el juego con el acceso directo **"(Patch and Run)"** que se creó. Esto parchea el juego una vez.
4. Cuando el juego cargue, **ciérralo**. XUnity habrá creado la carpeta `AutoTranslator\` con su configuración.

> **¿Y si sale una versión nueva de XUnity?** Esta herramienta solo usa dos cosas de XUnity: su archivo de configuración (`Config.ini`) y el formato de sus archivos de traducción (`original=traducción`). Ambos se mantienen igual desde hace años, así que lo normal es que versiones nuevas también funcionen. Aun así, solo está **probada con la 5.6.4**: si usas otra, la ventana lo indica con un aviso en amarillo; si los textos no salen traducidos, instala la 5.6.4.

> **Recomendado:** antes del paso 2, haz una copia de la carpeta `<Juego>_Data\Managed\` por si quieres dejar el juego como estaba.

### 2. Traducir

1. Descarga `UnityOfflineLocalization-vX.Y.Z-windows.zip` (la versión más reciente) desde las [releases](https://github.com/TheChrisVazquez/unity-offline-location/releases) y descomprímelo.
2. Abre **`UnityOfflineLocalization.exe`**:
   - Si lo copias dentro de la carpeta del juego (junto al `.exe` del juego), detecta el juego solo.
   - Si no, arrastra la carpeta del juego a la ventana o pulsa **"Elegir juego…"** y elige el `.exe` del juego.
3. La ventana muestra el juego y si XUnity está listo (✔ en verde). Pulsa **Traducir** y espera a que la barra termine (unos segundos o minutos, según el juego).
4. Cuando diga *"Listo"*, pulsa **Jugar** o cierra la ventana.

### 3. Jugar

Abre el juego **con su `.exe` normal**. Los textos saldrán en español.

- Solo hace falta usar "(Patch and Run)" otra vez si el juego se actualiza o se reinstala.
- Si Windows muestra *"¿Desea abrir este archivo?"*, pulsa **Ejecutar**.

### Volver a traducir

Si el juego se actualiza, vuelve a pulsar **Traducir**. Lo ya traducido se reutiliza desde la caché, así que solo se envía a Google lo nuevo.

### Deshacer

Pulsa **Restaurar** en la ventana. Borra el archivo de traducciones y devuelve la configuración de XUnity a como estaba. Para quitar XUnity por completo, restaura la copia de `<Juego>_Data\Managed\` y borra las carpetas `AutoTranslator\` y `ReiPatcher\`.

## Archivos que crea en la carpeta del juego

| Archivo | Para qué sirve |
|---|---|
| `uol-project.json` | Todos los textos extraídos, con su traducción y su estado. Se puede revisar o editar. |
| `uol-cache.json` | Caché de Google, para no volver a pedir lo ya traducido. |
| `AutoTranslator\Translation\es\Text\_Offline.txt` | Las traducciones que lee XUnity. |
| `AutoTranslator\Config.ini.uol-backup` | Copia de la configuración original de XUnity. |

## Limitaciones conocidas (v0.0.5)

- Solo juegos **Mono**, solo **inglés → español latino** y solo **Google Translate gratis**.
- XUnity se instala a mano (paso 1).
- Es traducción automática sin revisar. Los nombres propios de los créditos (fuentes, assets) pueden salir traducidos.
- Si el juego arma un texto uniendo varias partes mientras corre (por ejemplo, `"Tienes " + n + " monedas"`), ese texto puede quedar en inglés.
- El endpoint gratuito de Google no es oficial: puede limitar las peticiones o cambiar sin aviso. Si pide esperar, la herramienta espera sola. Si se cancela, al volver a ejecutarla continúa donde quedó.
- Windows SmartScreen puede advertir que `UnityOfflineLocalization.exe` no está firmado. Pulsa *Más información → Ejecutar de todas formas*.

## Para desarrolladores

Requiere el [.NET SDK](https://dotnet.microsoft.com/download) (10 o superior). El ejecutable apunta a .NET Framework 4.8.

```bash
dotnet build UOL.sln -c Release
# Ejecutables únicos (con las DLL embebidas mediante Costura.Fody):
src/UOL.App/bin/Release/net48/UnityOfflineLocalization.exe   # la ventana (lo que se publica)
tools/UOL.Cli/bin/Release/net48/uol.exe                      # consola, para pruebas
```

Comandos de la consola (no se incluye en la release; sirve para pruebas y depuración):

```
uol all       <juego> [proyecto.json]   extraer + traducir + aplicar
uol extract   <juego> [proyecto.json]
uol translate <juego> [proyecto.json]
uol apply     <juego> [proyecto.json]
uol restore   <juego>
uol detect    <juego>
```

Estructura del código:

- `src/UOL.Core`: detección del juego, extractor (AssetsTools.NET + dnlib), traductor, post-procesado y escritura del archivo de XUnity.
- `src/UOL.App`: interfaz gráfica WinForms (`UnityOfflineLocalization.exe`).
- `tools/UOL.Cli`: herramienta de consola (`uol.exe`) para desarrollo.

### Publicar una versión

Al subir un tag `v*`, GitHub Actions compila `UnityOfflineLocalization.exe` y crea una *release* con el `.zip`:

```bash
git tag v0.0.6
git push origin v0.0.6
```

## Créditos y licencias de terceros

- [XUnity.AutoTranslator](https://github.com/bbepis/XUnity.AutoTranslator) (MIT). No se incluye; se instala aparte.
- [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) (MIT).
- [dnlib](https://github.com/0xd4d/dnlib) (MIT).
- [Mono.Cecil](https://github.com/jbevain/cecil) (MIT).
- [Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json) (MIT).
- [Costura.Fody](https://github.com/Fody/Costura) (MIT).

Herramienta para uso personal sobre juegos que tienes. No redistribuyas archivos de los juegos.
