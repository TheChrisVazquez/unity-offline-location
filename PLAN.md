# Unity Offline Localization — Traductor offline para juegos Unity

**Autor:** Chris Vazquez ([@TheChrisVazquez](https://github.com/TheChrisVazquez)). La autoría del proyecto es únicamente suya. Los commits no llevan coautores (`Co-Authored-By`) ni otras atribuciones.

## 1. Problema

**XUnity.AutoTranslator** (con ReiPatcher o BepInEx) traduce mientras juegas: detecta un texto nuevo, lo manda a un servicio online (Google, DeepL, etc.) y lo muestra cuando llega la respuesta. Esto trae problemas:

- **Delay**: el texto aparece en el idioma original y cambia al traducido después de un rato.
- **Límites de peticiones**: Google bloquea temporalmente al detectar muchas peticiones seguidas, y entonces la traducción se detiene.
- **Dependencia de internet** mientras se juega.
- **Calidad sin revisar**: nadie revisa la traducción antes de que la veas.

## 2. Objetivo

Crear una herramienta que haga la traducción **antes** de jugar, en tres pasos:

```
┌───────────┐     ┌─────────────┐     ┌───────────┐     ┌────────────┐
│ EXTRAER   │ ──▶ │ TRADUCIR    │ ──▶ │ (REVISAR) │ ──▶ │ APLICAR    │
│ diálogos  │     │ por lotes   │     │ opcional  │     │ en el juego│
└───────────┘     └─────────────┘     └───────────┘     └────────────┘
   assets /          Google Translate     CSV en          archivo de
   capturas XUnity   (gratis) + caché     Excel           traducción XUnity
```

Durante el juego no se hace **ninguna petición en tiempo real**: todo el texto ya está traducido.

### Alcance actual

| | Ahora (v1) | A futuro |
|---|---|---|
| **Distribución** | **Un solo `.exe`**. El usuario no instala nada: ni Python, ni .NET, ni BepInEx, ni XUnity | — |
| **Sistema operativo** | Solo **Windows** 10/11 | Linux (Steam Deck / Proton) y macOS |
| **Backend del juego** | Solo **Mono** (`<Juego>_Data/Managed/Assembly-CSharp.dll`) | **IL2CPP** (`GameAssembly.dll`, requiere Il2CppDumper y BepInEx 6) |
| **Idiomas** | Solo **inglés → español latino** (`en` → `es-419`) | Otros pares de idiomas (japonés, chino, etc.) seleccionables en la GUI |
| **Motor de traducción** | Solo **Google Translate gratis** (sin API key) | APIs con **token/clave** (DeepL, Google Cloud, OpenAI/Claude…) y **servidores locales** (LibreTranslate, Argos, NLLB, LLM local con Ollama/LM Studio) |

Todo lo que dependa de IL2CPP o de otros motores de traducción queda fuera de la v1. Aun así, el código se diseña con interfaces intercambiables (`ITranslator`, extractores) para poder añadirlos después sin reescribir nada.

**Usuario objetivo**: alguien que solo sabe ejecutar un `.exe`. La app hace todo lo demás.

---

## 3. Decisión clave: reutilizar XUnity como motor de inserción

### Enfoque híbrido

- **Nuestro `.exe`** extrae y traduce los textos, y genera los archivos de traducción.
- **XUnity.AutoTranslator** inserta las traducciones dentro del juego. El usuario no lo descarga: el `.exe` lo lleva dentro y lo instala automáticamente, con el `Endpoint` desactivado para que nunca haga peticiones.

### ¿Por qué no un insertador 100 % propio?

Parchear los assets directamente obliga a resolver varios problemas:
- Fuentes sin `ñ`, `á`, `¿`, `¡`.
- Atlas de TextMeshPro.
- Bundles comprimidos.
- Un formato de diálogo distinto en cada juego.

Además, no cubre el texto que se genera en ejecución. XUnity ya resuelve todo esto: engancha UGUI, TextMeshPro, NGUI e IMGUI, tiene fuentes de respaldo (`OverrideFont`, `FallbackFontTextMeshPro`), acepta reglas regex y carga traducciones desde `.txt`. Hacerlo propio sería mucho más trabajo y funcionaría en menos juegos.

### ¿Por qué BepInEx 5 y no ReiPatcher?

- **ReiPatcher modifica las DLL del juego**.
- **BepInEx 5** carga los plugins mediante un proxy (`winhttp.dll`, Doorstop) **sin tocar ningún archivo del juego**. Es más fácil de automatizar y, para desinstalar, basta con borrar los archivos añadidos.

### ¿Por qué un `.exe` y no un `.html`?

Una página web no puede escribir de forma fiable en la carpeta del juego ni instalar BepInEx. Además, las peticiones a Google desde el navegador pueden quedar bloqueadas por CORS.

### Formato de traducción de XUnity

Los archivos de traducción son texto plano en esta ruta:

```
BepInEx/Translation/<lang>/Text/*.txt
```

Su contenido tiene este formato:

```
Did you bring the medicine?=¿Trajiste la medicina?
Find something to eat=Busca algo de comer
r:"^(.+) leveled up!$"=¡$1 subió de nivel!
```

### Español latino

- Google Translate gratis **no distingue** entre español de España y español latino: para los dos usa el código `es`. Su salida suele ser bastante neutra, pero a veces usa formas de España ("vosotros", "coger", "ordenador").
- Para que suene latino, se aplica una **pasada de post-procesado** con un glosario `es-ES → es-419` (`vosotros` → `ustedes`, `coger` → `tomar`, `ordenador` → `computadora`…). El usuario puede editar ese glosario.
- En XUnity el idioma destino se configura como `es`. La carpeta de traducciones queda en `BepInEx/Translation/es/`.

> ⚠️ Fase 0: confirmar con la versión de XUnity que vayamos a embeber los nombres exactos de las claves de `Config.ini` y las rutas de los archivos, porque cambian un poco entre versiones.

---

## 4. Componentes

### 4.1 Instalador

- Detecta el juego: el usuario elige la carpeta o arrastra el `.exe` del juego.
  - Comprueba que sea **Mono**: debe existir `*_Data/Managed/Assembly-CSharp.dll`. Si encuentra `GameAssembly.dll`, avisa de que IL2CPP todavía no está soportado.
  - Detecta la **arquitectura** del exe del juego (x86 o x64) leyendo la cabecera PE, para elegir el BepInEx correcto.
- Descomprime **BepInEx 5 y XUnity.AutoTranslator**, que van embebidos en el `.exe` como recursos. No descarga nada.
- Escribe `AutoTranslatorConfig.ini` con el idioma de origen y destino, el `Endpoint` vacío y la fuente de respaldo.
- Guarda un **manifiesto** (`uol-install.json`) con todos los archivos añadidos, para poder desinstalar limpiamente.
- Si BepInEx o XUnity ya están instalados, los respeta y solo añade los archivos de traducción.

### 4.2 Extractor

Sirve para obtener todos los textos del juego **sin necesidad de jugarlo**.

| Fuente | Cómo | Herramienta |
|---|---|---|
| `TextAsset` (JSON, CSV, XML, `.txt`, scripts de Ink/Yarn) | Leer los `.assets` / AssetBundles | **AssetsTools.NET** (C#, MIT) |
| `MonoBehaviour` con datos de diálogo (Fungus, Naninovel, Dialogue System, I2 Localization, tablas de Unity Localization) | Leer los campos serializados (*typetree*) | AssetsTools.NET usando las DLL de `Managed/` *(IL2CPP a futuro, con **Il2CppDumper**)* |
| **Textos escritos directamente en el código** (`ldstr` en `Assembly-CSharp.dll`) | Leer las cadenas literales del IL, filtrando las que son logs o nombres internos | **dnlib** o **Mono.Cecil** (C#, MIT), solo lectura |
| `StreamingAssets` (JSON, CSV, bases propias) | Lectores específicos para cada formato | C# |
| Texto que se genera en ejecución (nombres, números, textos compuestos) | Lo que XUnity haya capturado mientras se jugaba | Importar `_AutoGeneratedTranslations.txt` o los textos sin traducir |

**Salida**: un archivo de proyecto, `uol-project.json`, que se guarda junto al juego:

```json
{
  "game": "NombreDelJuego",
  "source_lang": "en",
  "target_lang": "es-419",
  "entries": [
    {
      "id": "sharedassets0.assets/TextAsset/dialog_ch1#42",
      "source": "Good morning, {0}.\n<color=red>Careful</color>",
      "translation": "",
      "status": "pending",
      "context": "dialog_ch1"
    }
  ]
}
```

Estados posibles: `pending` → `machine` → `reviewed` (y `skip` para textos que no se deben traducir).

### 4.3 Traductor (Google Translate gratis)

- **Endpoint gratuito no oficial** (`translate.googleapis.com/translate_a/single?client=gtx...`), llamado con `HttpClient`.
- **Deduplicación**: cada texto único se traduce una sola vez, aunque aparezca muchas veces en el juego.
- **Lotes**: varias líneas se juntan en una sola petición usando un separador seguro, con un límite de caracteres por petición (unos 4–5k).
- **Pausas y reintentos**: espera entre peticiones y, si Google responde con 429 o un error, se reintenta esperando cada vez más tiempo (*backoff* exponencial).
- **Caché persistente** (`uol-cache.json`): clave `hash(source, src_lang, tgt_lang)` → traducción. Si el proceso se interrumpe, se reanuda sin repetir lo que ya estaba traducido. La interfaz muestra el progreso y tiene botones de **pausar** y **reanudar**.
- **Protección de marcadores** (muy importante): antes de traducir, los elementos que no deben cambiar se reemplazan por tokens, y después se restauran:
  - Rich text: `<color=...>`, `<b>`, `<size=..>`, sprites de TMP `<sprite=..>`
  - Placeholders: `{0}`, `{name}`, `%s`, `%d`, `[player]`, `$var`
  - Saltos de línea `\n` y códigos de control propios del juego
- **Validación**: después de traducir se comprueba que estén los mismos marcadores que en el original. Si falta alguno, la entrada se marca para revisarla a mano.

> ⚠️ El endpoint gratuito no es una API oficial. Puede cambiar o bloquear sin aviso, y es para uso personal. En la v1 es el **único motor**, pero el traductor se implementa detrás de la interfaz `ITranslator`. Así, más adelante se podrán añadir motores con token (DeepL, Google Cloud, OpenAI/Claude) o servidores locales (LibreTranslate, Argos, NLLB, Ollama).

### 4.4 Revisión (opcional)

- **Exportar e importar CSV** (UTF-8 con BOM, para que Excel lo abra bien) y así editar la traducción en Excel o Google Sheets.
- Un glosario (`glossary.csv`) para que nombres propios y términos del juego se traduzcan siempre igual. Se aplica antes y después de traducir.

### 4.5 Aplicador

- Genera `BepInEx/Translation/es/Text/_Offline.txt` con líneas `original=traducción`, escapando `=`, saltos de línea, etc. según el formato de XUnity.
- Genera reglas regex (`r:"..."=...`) para los textos con partes variables, por ejemplo `"{0} obtuvo {1} de oro"`.

### 4.6 Restaurar / desinstalar

- Borra los archivos que figuran en el manifiesto. El juego queda exactamente como estaba.

### 4.7 Parcheo directo de assets *(futuro / opcional)*

Este modo sustituiría los textos dentro de los assets, sin usar XUnity, y siempre con backup previo. Solo se plantea para juegos donde XUnity no funcione. Hay que resolver fuentes, bundles comprimidos y checksums. No entra en la v1.

---

## 5. Stack

- **C# sobre .NET Framework 4.8 + WinForms**
  - .NET Framework 4.8 viene preinstalado en Windows 10 y 11, así que el `.exe` pesa unos pocos MB y no necesita instalar ningún runtime.
  - Las librerías se fusionan dentro del exe con **Costura.Fody**, para que sea un único archivo.
  - Si en el futuro hace falta multiplataforma, se puede migrar a .NET 8 self-contained, aunque ese exe pesa unos 150 MB.
- **AssetsTools.NET**: lectura de assets y typetree. Es netstandard2.0, compatible con net48.
- `HttpClient` para Google y **Newtonsoft.Json** para el proyecto y la caché.
- **Recursos embebidos**: los zips de BepInEx 5 (x86 y x64) y de XUnity.AutoTranslator (versión BepInEx), junto con sus archivos LICENSE.
- **Herramientas de apoyo para desarrollo** (el usuario final no las usa): AssetRipper / AssetStudio para explorar los assets, dnSpy/ILSpy.

## 6. Estructura del proyecto

```
unity-offline-location/
├─ PLAN.md
├─ UOL.sln
├─ src/
│  ├─ UOL.App/                  # GUI WinForms → UnityOfflineLocalization.exe
│  │  ├─ MainForm.cs            # pasos: Juego → Instalar → Extraer → Traducir → Aplicar
│  │  └─ Resources/             # zips embebidos (copiados desde vendor/)
│  └─ UOL.Core/                 # lógica, sin dependencias de la interfaz
│     ├─ Game/GameDetector.cs   # Mono/IL2CPP, x86/x64, rutas
│     ├─ Install/Installer.cs   # BepInEx + XUnity, Config.ini, manifiesto
│     ├─ Extract/
│     │  ├─ AssetsExtractor.cs  # TextAsset / MonoBehaviour (AssetsTools.NET)
│     │  ├─ XUnityImporter.cs   # textos ya capturados por XUnity
│     │  └─ Formats/            # json, csv, ink, yarn, i2loc…
│     ├─ Translate/
│     │  ├─ ITranslator.cs
│     │  ├─ GoogleFreeTranslator.cs
│     │  ├─ TranslationCache.cs
│     │  └─ Placeholders.cs     # enmascarar / restaurar / validar
│     ├─ Apply/XUnityWriter.cs
│     └─ Project/UolProject.cs  # modelo de uol-project.json
├─ vendor/                      # BepInEx 5 x86/x64, XUnity.AutoTranslator + LICENSE
└─ tests/UOL.Core.Tests/
```

## 7. Uso (para el usuario final)

1. Descarga `UnityOfflineLocalization.exe` y lo abre. No hay instalación.
2. **Elegir juego**: selecciona la carpeta del juego o arrastra su `.exe`. La app muestra si es Mono o IL2CPP y si es x86 o x64.
3. **Instalar**: un clic, y la app instala BepInEx y XUnity en modo offline.
4. **Extraer**: un clic, y la app muestra cuántos textos encontró.
5. **Traducir**: en la v1 los idiomas vienen fijos: inglés → español latino. Ve una barra de progreso y puede pausar o reanudar.
6. *(Opcional)* **Exportar CSV** → editar en Excel → **Importar CSV**.
7. **Aplicar**: la app escribe el archivo de traducción. Ya se puede jugar sin delay.
8. **Restaurar**: deja el juego como estaba.

## 8. Hoja de ruta

### Estado actual: v0.0.1 (14/12/2026)

Hecho y probado con Shelfwatcher (el juego se ve en español en pantalla):

- ✅ **Fase 0**, hecha con XUnity 5.6.4 + ReiPatcher en lugar de BepInEx.
- ✅ **Extracción estática** sin jugar:
  - textos de UI en escenas (TMP y UI.Text);
  - campos de texto de los scripts del juego;
  - cadenas del código con clasificación por uso.
  - No necesita typetree ni `classdata.tpk`.
- ✅ **Traducción** con Google gratis:
  - lotes, caché y reintentos;
  - validación de marcadores, con reintento enmascarado si se pierden;
  - post-procesado a español latino (tuteo, léxico, nombres propios).
- ✅ **Aplicación**: genera `_Offline.txt` con el escapado de XUnity y deja XUnity en modo offline. `restore` lo deshace.
- ✅ **Distribución**:
  - `uol.exe` es un único archivo (Costura.Fody) que funciona arrastrando y soltando;
  - release automática al subir un tag `v*`.
- ✅ **GUI WinForms** (`UnityOfflineLocalization.exe`, un solo archivo): detecta el juego si está en su carpeta, también por arrastrar o "Elegir juego…"; muestra el estado de XUnity; botones Traducir (con barra de progreso y Cancelar), Jugar, Restaurar y Abrir carpeta. La consola y la ventana comparten el mismo flujo (`UOL.Core.Pipeline.LocalizationPipeline`).

Pendiente para las próximas versiones:

- ⏳ **Instalación automática de XUnity** desde el propio exe.
- ⏳ **Revisión**: exportar e importar CSV, y glosario de términos que no se traducen (créditos, nombres de fuentes y assets).
- ⏳ **Textos compuestos en ejecución**: modo captura o reglas regex.

| Fase | Entregable | Criterio de éxito |
|---|---|---|
| **0. Investigación** | Probar a mano BepInEx 5 + XUnity con el endpoint desactivado y un `.txt` hecho a mano | El juego muestra la traducción manual al instante y no hace peticiones |
| **1. MVP (exe mínimo)** | GUI con: detectar juego, instalar, importar lo capturado por XUnity, traducir con Google y caché, aplicar, restaurar | Un usuario sin conocimientos traduce de golpe lo que XUnity ya capturó, usando solo el `.exe` |
| **2. Extracción estática** | `AssetsExtractor` para `TextAsset` | Se extraen los diálogos de un juego Mono sin jugarlo |
| **3. MonoBehaviour (Mono)** | Soporte de typetree y de los formatos más comunes de diálogo | Se extraen los diálogos guardados en MonoBehaviours de un juego Mono |
| **4. Robustez** | Marcadores, glosario, validación, regex para textos con variables, CSV | 0 errores visibles de tags en pruebas |
| **5. Motores con token** *(futuro)* | Backends con API key: DeepL, Google Cloud, OpenAI/Claude | Se elige el motor en la GUI sin tocar el resto del pipeline |
| **6. Servidores locales** *(futuro)* | LibreTranslate, Argos, NLLB, LLM local (Ollama / LM Studio) | Traducción 100% offline, sin internet |
| **7. IL2CPP** *(futuro)* | Il2CppDumper + BepInEx 6 + typetree generado | Funciona con al menos 1 juego IL2CPP |
| **8. Extras** *(futuro)* | Parcheo directo de assets, plugin propio de captura | — |

## 9. Riesgos y limitaciones

- **Texto generado en ejecución**: los textos que se arman con variables no aparecen completos en los assets. Se cubren con reglas regex o con lo que XUnity capture mientras se juega.
- **Formatos propietarios**: algunos juegos cifran o comprimen sus datos de diálogo con métodos propios, y hay que tratarlos caso por caso.
- **Antivirus**: un `.exe` que extrae DLL (como `winhttp.dll`) en la carpeta de otro programa puede dar falsos positivos. Para mitigarlo: firmar el exe, publicar el código fuente y explicarlo en el README.
- **Arquitectura**: si se instala el BepInEx equivocado (x86 o x64), el plugin no carga. Por eso se detecta leyendo la cabecera PE del exe del juego.
- **Juegos que ya tienen mods**: si ya hay BepInEx u otro loader, no hay que sobrescribirlo. El instalador lo detecta y se adapta.
- **Licencias**: BepInEx es LGPL-2.1 y XUnity.AutoTranslator es MIT. Se pueden redistribuir, pero hay que incluir sus avisos de licencia dentro del exe y en el repositorio.
- **Imágenes con texto**: no entran en el alcance de este proyecto. XUnity permite reemplazar texturas por separado.
- **Calidad de la traducción automática**: no tiene contexto. Agrupar líneas de la misma escena en un lote ayuda un poco.
- **Términos de uso**: el endpoint gratuito de Google no está pensado para uso masivo. Hay que usarlo con moderación, mantener una caché agresiva y tener backends alternativos listos.
- **Legal**: la herramienta es para uso personal sobre juegos que tienes. No se deben redistribuir assets del juego, solo, como mucho, los archivos de traducción.

## 10. Juego de prueba: *Shelfwatcher The Naughty List*

Análisis inicial (14/12/2026), solo de lectura:

| Dato | Valor |
|---|---|
| Unity | **6000.3.29f1** (Unity 6.3) |
| Backend | **Mono**, x64 (`MonoBleedingEdge`, `Managed/Assembly-CSharp.dll`) |
| UI de texto | TextMeshPro (`Unity.TextMeshPro.dll`) |
| `StreamingAssets` | No existe |
| Idioma original | Inglés |

**Hallazgos:**
- **Los diálogos están escritos directamente en el código** (`Assembly-CSharp.dll`, unas 140 cadenas con forma de frase). Por ejemplo: *"Did you bring the medicine?"* o *"Henry, sweetheart, could you bring me my medicine? It's in the kitchen."* No están en `TextAsset` ni en tablas de localización.
  → Para este tipo de juego, el extractor de **cadenas del IL** es imprescindible desde el MVP, no solo el de assets.
- En los assets (`level*`, `sharedassets*`) casi todo son **nombres de GameObjects y materiales** ("Cranberry bulbs on the fir"), que no se muestran en pantalla. Hay que filtrarlos para no traducir texto que el jugador nunca ve.
- Entre las cadenas del código también hay **logs de depuración** ("DistortedGrandma: no head bone.") que hay que descartar. Sirven como heurística: prefijo `Clase:`, menciones a "Inspector", rutas, etc.
- **Riesgo**: Unity 6.3 es muy reciente. Hay que verificar en la Fase 0 que BepInEx 5 y XUnity cargan bien en esta versión.
- Las fuentes del juego (Arimo, Special Elite, Reenie Beanie) en principio incluyen los caracteres latinos con acentos. Hay que comprobar que los atlas de TMP tengan `ñ`, `á` y `¿`.

### Fase 0 — resultados (14/12/2026, XUnity 5.6.4 + ReiPatcher)

- ✅ **XUnity carga en Unity 6.3.** Engancha TextMeshPro, UGUI y UIElements. Solo falla un gancho menor, `TMP_Text_SetCharArray_Hook3`.
- ✅ **Modo offline confirmado.** Con `Endpoint=` vacío, `FromLanguage=en` y `Language=es`, carga `AutoTranslator/Translation/es/Text/_Offline.txt`. El log dice *"Translations generated: 8"*.
- ✅ **Confirmado en pantalla**: la escena del brillo (`level1`) se mostró traducida al español, con acentos correctos. El resto de los textos de prueba no llegaron a aparecer en esa sesión.
- ⚠️ Con `Endpoint=` vacío, XUnity **no registra en ningún sitio los textos que ve sin traducción**. Por eso no sirve, tal cual, para descubrir qué textos se muestran realmente.
- ⚠️ Buscar cadenas "a ciegas" en las escenas mezcla los textos visibles (*"Asset Credits"*, *"Confirm"*) con cientos de nombres de objetos (*"Grass 01 - Back Face"*).

**Consecuencias para el extractor:**
1. **Assets**: leer con typetree solo el campo `m_text` de los componentes `TextMeshProUGUI`, `TextMeshPro` y `UI.Text`, en vez de todas las cadenas del archivo. Así se obtienen exactamente los textos de la interfaz de cada escena.
2. **Código**: de las cadenas literales del IL, quedarse solo con las que llegan a `set_text`, `SetText` o a los métodos de diálogo del juego, y descartar logs y nombres internos.
3. **Modo captura (opcional)**: el `.exe` levanta un servidor HTTP local y configura XUnity con `Endpoint=CustomTranslate` apuntando a él. El usuario juega un rato y el servidor guarda cada texto que XUnity ve, devolviendo el original sin cambios. Así se descubre el texto generado en ejecución. Después se vuelve a `Endpoint=` vacío.
- **Claves reales de `AutoTranslator/Config.ini`** (versión ReiPatcher):
  - `[Service] Endpoint`
  - `[General] Language` y `FromLanguage`, que por defecto valen `en` y `ja`.
  - `[Files] Directory=Translation\{Lang}\Text`
  - `[Behaviour] EnableSilentMode`. Con `False`, XUnity registra más actividad en el log.
- **ReiPatcher** solo modifica `UnityEngine.CoreModule.dll`. El resto son archivos nuevos en `Managed/`, en `ReiPatcher/` y en `AutoTranslator/`. XUnity crea la carpeta `AutoTranslator/` la primera vez que se abre el juego.
- **Log del juego**: `%USERPROFILE%\AppData\LocalLow\<Company>\<Product>\Player.log`. La empresa y el producto se leen de `*_Data/app.info`.

**Problemas encontrados que el `.exe` debe resolver:**
- **Marca de "descargado de internet"** (`Zone.Identifier`): si se abre el juego por el shell de Windows, aparece un aviso de seguridad que bloquea el lanzamiento. Lanzarlo directamente con `CreateProcess` (`UseShellExecute=false`) lo evita. El instalador debe avisar de esto o quitar la marca con permiso del usuario.
- **El instalador de XUnity y `ReiPatcher.exe` necesitan una consola real**: el instalador espera que se pulse una tecla al terminar, y ReiPatcher falla si no tiene consola. Nuestro `.exe` debe lanzarlos en una ventana propia o hacer el parcheo por su cuenta.
- El acceso directo "(Patch and Run)" también abre el juego. Para parchear sin abrirlo, se usa un `.ini` sin la sección `[Launch]`.

## 11. Próximo paso inmediato

1. Probar la v0.0.1 con otros juegos Mono para ajustar las heurísticas del extractor.
2. Exportar e importar CSV, y glosario de términos que no se traducen.
3. Instalación automática de XUnity desde la ventana (embebido, con su licencia MIT).
4. Tabla en la ventana para revisar y corregir traducciones antes de aplicarlas.
