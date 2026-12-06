# Distribución experimental v0.1.0 — issue #11

El propietario autorizó el 06/12/2026 publicar la versión experimental y continuar los issues del roadmap con fusiones verificadas. MIT fue elegida expresamente, Copyright (c) 2026 Pablo Viqueira. La preparación #11 va a develop; la estabilización usa release/0.1.0 hacia main y sincronización posterior a develop. La autorización no sustituye los gates técnicos de cada artefacto.

## Qué contiene y qué soporta

Windows x64, carpeta autocontenida .NET 10.0.15, Avalonia 12.2.0 y DuckDB.NET 1.5.6.1/DuckDB 1.5.6. Se extrae y abre `DataDiffExplorer.Desktop.exe`; no requiere instalar un runtime .NET separado. No hay instalador, registro de servicios, permisos de administrador, cuenta, API de pago ni coste adicional obligatorio. El entorno de ejecución contiene sus bibliotecas nativas y extensión SQLite verificada; la preparación de herramientas/avisos es la que requiere red.

| Función | Alcance del candidato |
| --- | --- |
| Fuentes locales | Esquema y clave explícita CSV/Parquet/SQLite/DuckDB, con límites y advertencias de #6/#7 |
| Diff de filas | Solo tablas DuckDB planas compatibles, una clave por lado, hasta 32 columnas/celdas de texto de 4096 caracteres |
| Revisión | Páginas de 50, conteos, detalle y cancelación; no dataset completo en la UI |
| Informe | JSON local completo hasta 100.000 diferencias/256 MiB; nunca sobrescribe; sin SQL/rutas de origen |

No se anuncia diff CSV/Parquet/SQLite, anidados, claves compuestas, instalador firmado, edición, conexión remota, persistencia de sesiones ni recuperación tras crash. [Notas de selección](DATASET_SELECTION.md), [diff](DIFF_REVIEW.md), [informe](LOCAL_REPORT.md) y [CI](CI.md) definen el comportamiento real.

## Reproducir preparación y empaquetado

PowerShell 7 desde la raíz; sin cambiar políticas de Windows ni herramientas globales:

```powershell
./scripts/ci.ps1                            # preparación con red + regresiones/publish
./scripts/package-candidate.ps1 -PrepareNotices # preparación con red, caché de avisos y hashes
./scripts/package-candidate.ps1             # SDK/paquetes/avisos ya preparados; sin restore ni descargas
```

Cada ejecución crea un directorio nuevo en `.tools/candidates/<UTC>`, sin sobrescribir otros candidatos. Contiene `payload/`, ZIP, `extracted/`, `candidate.json` y SHA256SUMS. Publica sin PDB del proyecto y excluye únicamente PDB nativos opcionales de la carpeta recién creada (Skia/HarfBuzz: 104.951.808 bytes), conservando el caché NuGet. No se empaquetan SDK, tests, datos privados o credenciales.

`third-party/` reúne metadata, hashes de paquetes, licencias/avisos proporcionados por los NuGet y 48 textos suplementarios oficiales fijados por commit/hash. Incluye los avisos del runtime .NET y los nativos Skia/HarfBuzz/ANGLE. El manifiesto enumera SHA256/tamaño de todos los archivos excepto él mismo; su propio hash se registra fuera en candidate.json. Se comprueba cada archivo después de extraer el ZIP a una carpeta nueva. Eso verifica integridad del artefacto exacto, **no** reconstrucciones byte a byte idénticas entre máquinas (timestamps ZIP/imagen del SDK pueden variar).

## Candidato final con MIT y revisión de terceros

Generado desde `d148da6914d961c811db8fda45fb7b55240ac718`, revisión `20261206T151315006`. Contiene LICENSE, THIRD_PARTY_NOTICES.md y revisión técnica con 23 paquetes/digests y cinco binarios nativos/SHA256. El empaquetador rechaza dependencias o binarios diferentes de los revisados. Ver [alcance y atribuciones](THIRD_PARTY_NOTICES.md): no es una opinión legal ni SBOM del enlace.

| Dato | Resultado |
| --- | --- |
| Archivos / bytes extraídos | 343 / 171.125.036 |
| Bytes ZIP | 71.141.568 |
| SHA256 ZIP | `35E85315361F067ABD317F60F1B8E4379CE4452E768387E016AC1C58B6904A32` |
| SHA256 manifiesto | `5FB5EE653C6C05A867C7E0701A36B5C6ECC8E4147E4DE95D632E683AB0273F12` |
| Preparación/empaquetado | 48 avisos fijados verificados; publish sin restore, hashes nativos/NuGet y round-trip correctos |

Regresión local de este código: `./scripts/dev.ps1 test`, 58/58 correctas, 0 omitidas, build sin avisos/errores. No hay cambios en src/tests respecto al candidato anterior; los tres ejecutables del proyecto se recompilaron y tienen hashes distintos. La prueba del artefacto final se registra separadamente del smoke histórico siguiente.

### Prueba del ZIP final en la VM

El 06/12/2026 se verificaron dentro del invitado el SHA256 del ZIP final `35E85315361F067ABD317F60F1B8E4379CE4452E768387E016AC1C58B6904A32`, el hash externo de su manifiesto y sus 343 archivos. Se extrajo en una carpeta nueva. Cuenta normal (`isElevated=false`), sin añadir SDK/runtime/VC++/Guest Additions y con red desconectada. `coreclr.dll`, Skia y HarfBuzz se cargaron desde esa carpeta.

La GUI abrió sin selecciones; se eligieron `a.duckdb`/`b.duckdb`, `main.data` e `id` en ambos lados. Claves únicas/completas, esquemas compatibles y aviso de orden distinto. Diff: **1 añadida (4), 1 eliminada (3), 1 modificada (2), 0 desconocidas**. Se seleccionó el detalle de la modificación y se distinguieron NULL, cadena vacía y lados ausentes. Cierre normal con código **0**. Inventarios antes/después: **343 archivos del paquete y 8 entradas idénticos**, sin adicionales. [Resumen de evidencia](evidence/experimental-candidate.json).

Esta repetición cubre arranque, validación DuckDB, diff/detalle y cierre. Exportación, cuatro lectores y reapertura corresponden al smoke histórico documentado debajo, no a una repetición con el ZIP nuevo. El código de aplicación no cambió en #11; las 58 regresiones y el CI verifican ese código. No se ejecutó esa suite dentro de la VM.

El laboratorio necesitó corregir el cargador óptico sin espera de teclado y retirar el atributo de solo lectura heredado del DVD únicamente de sus propios archivos de observación/copia. VirtualBox falló al apagar Windows PE; se conservaron registros y se repitió la transferencia. La prueba final del producto sí terminó con código 0 e integridad comprobada. No se cambiaron protecciones del host ni entradas de datos para resolverlo. Registros privados en `.tools/vm-validation/completed-final-session-serial.jsonl` y `verified-final-session.json`; no se distribuyen VM, credenciales o capturas.

`candidate.json` y CANDIDATE-README conservan el estado al generar el ZIP (prueba/publicación aún pendientes entonces); la evidencia posterior y autorización quedan aquí, sin alterar el artefacto. El paquete público conservará exactamente ese SHA256.
## Artefacto histórico medido y comprobado

Revisión `20261205T033847285`, binarios construidos desde `ea1879062d22d2d87088087e861ca84c442a7220` (develop tras #10). Las herramientas/documentación de esta PR se revisan aparte; el candidato no afirma incluir un futuro commit de la PR.

| Dato | Resultado |
| --- | --- |
| Archivos extraídos | 331 |
| Tamaño extraído | 171.072.412 bytes (171,07 MB decimales) |
| ZIP | 71.120.002 bytes (71,12 MB decimales) |
| SHA256 ZIP | `6E02B339B1C9BF3252FD69BDE0CF1A5EDA0F5FDEA8D165CFFE763E641563DB01` |
| SHA256 manifiesto | `50D1D7B1BAE7680F67C26655467FDF29275285821F2D6DD66219C5C67D2E315C` |
| Firma del ejecutable | Authenticode `NotSigned`; no se ha comprado certificado ni cambiado confianza del sistema |

El archivo está en `.tools/candidates/20261205T033847285/data-diff-explorer-experimental-win-x64.zip`, no en GitHub Releases. El paquete anterior `20261204T185425420` y la ejecución fallida inicial se conservan como artefactos históricos; **no son** el ZIP final de esta revisión. La primera ejecución rechazó PDB nativos suministrados por los paquetes; se corrigió su exclusión y se repitió empaquetado/round-trip correctamente.

Prueba real del ZIP final en el Windows 11 de desarrollo, 05/12/2026, mediante computer-use: arrancó el `.exe` de `extracted`, ventana legible, cargó `a.duckdb` sintético y describió `main.data` con sus seis tipos. También cargó `a.sqlite`, enumeró/describió su tabla y mostró la advertencia de afinidad sin pérdida silenciosa. Se verificaron módulos del proceso: `coreclr.dll`, DuckDB, Skia/HarfBuzz y `sqlite_scanner.duckdb_extension` se cargaron **desde la carpeta extraída**. Esto prueba el uso del runtime/bibliotecas incluidos en este equipo, no una máquina virgen.

Cierre con código 0; los 331 archivos conservan sus hashes, sin archivos adicionales. Hash del fixture DuckDB antes/después `6694AF9AF00F2EA9421B9E30735DE2D551CEA31C334BBD0B408E074FBB66F374`; SQLite `E147A7BED0EC69E5DB6B904CAEB4BACF3FB8CC3E05DBB8EEF21C48DC64A750D7`. No se publican capturas del escritorio. Este smoke del artefacto exacto es de arranque/lectores, no una nueva prueba exhaustiva de todas las funciones del ZIP.

Regresiones de aplicación: **58/58 tests, 0 omitidos**, compilación/análisis/publish correctos en [CI de la PR #10](https://github.com/v1kz25/data-diff-explorer/actions/runs/47401489343) y [develop exacto del candidato](https://github.com/v1kz25/data-diff-explorer/actions/runs/47401847256). El empaquetado final se ejecutó localmente sin restore/red. No se han añadido tests que simulen un instalador o una máquina limpia inexistentes.

## Reproducir la prueba en Windows 11 limpio

El smoke del candidato exacto se completó el 06/12/2026 en una VM Windows 11 creada para esta prueba, sin SDK/runtime adicional. Para reproducirlo, usar una cuenta normal y desconectar la red después de transferir los dos ZIP:

1. Verificar el SHA256 del ZIP principal (PowerShell `Get-FileHash -Algorithm SHA256 <archivo>`), extraer completo en una carpeta nueva y abrir el `.exe` directamente. Registrar versión/build de Windows y cualquier error de dependencia/firma; no cambiar controles de seguridad para ocultar un fallo.
2. Extraer aparte `synthetic-smoke-fixtures.zip`, de esta misma carpeta de revisión: 8 archivos sintéticos del spike, 5.728 bytes comprimidos; SHA256 `9C0171070E2221FBD4ED98DDE28021D4CA140C2256980C4E4BB79D59EABB3BC3`. Su inventario/hash individual está en `fixtures.json`. Estos ZIP de datos son auxiliares locales de la prueba, no parte del producto.
3. Seleccionar DuckDB en ambos lados, `a.duckdb`/`b.duckdb`, tabla `main.data` y clave `id` explícitamente. Validar y comparar: deben verse 1 añadida, 1 eliminada y 1 modificada (NULL→vacío), con el lado de la fila ausente cuando corresponda.
4. Seleccionar la modificación, comprobar detalle y exportar a una ruta local nueva `.json`: claves 2/3/4, fecha ISO y TIMESTAMPTZ con UTC explícito. Repetir el destino: debe rechazar sobrescritura y conservar el primer archivo.
5. Revisar SQLite (`a.sqlite`), Parquet (`a.parquet`, anidado solo metadatos) y CSV (`a.csv`, tipos sin confirmar bloquean clave/diff) sin afirmar diff de filas de esos formatos.
6. Cerrar y volver a abrir. Registrar resultado, archivos auxiliares observados y hashes de entradas. El paquete debe seguir íntegro; las sesiones no persisten. No extrapolar a otro hardware/formato no probado.

### Resultado real en la VM — 06/12/2026

VM local con Windows 11 Enterprise Evaluation x64 es-ES, build 26300.9457, instalada desde la [ISO oficial de evaluación de Microsoft](https://www.microsoft.com/en-us/evalcenter/download-windows-11-enterprise). Host Windows 11 Home 10.0.26300, Ryzen 5 3600 (6 núcleos/12 procesadores lógicos), 25.676.767.232 bytes de RAM. Invitado: 6.144 MiB RAM, 3 CPU virtuales, disco dinámico de máximo 80 GiB, UEFI, Secure Boot y TPM 2.0; ambos últimos comprobados activos/listos dentro de Windows. Esta configuración describe el entorno probado, no un benchmark de la aplicación.

Se instaló VirtualBox base 7.2.22r175245 (GPL-3.0-only) con autorización expresa: únicamente `VBoxApplication`, sin Extension Pack ni componentes de USB físico, red puente/host-only o Python del host. Instalador firmado por Oracle America, SHA256 contrastado con el [SHA256SUMS oficial](https://download.virtualbox.org/virtualbox/7.2.22/): `AFD0FF1656CBE04ED88CE619594AE021419D97CCE89FA9BDC443E9A963F1713F`. El MSI terminó con código 0, sin reinicio del host. La primera ejecución falló por faltar `common.cab`; se conservó el registro y se repitió correctamente con el archivo del mismo instalador. La evaluación de Windows dura 90 días y no exigió pago/clave; no proporciona una licencia permanente de la VM.

ISO: 8.228.114.432 bytes, SHA256 local `8F344BEAA1C84646534E35F416B2086F6BEF54E521C09A997DC326A330E4C584`. Identifica la descarga recibida por HTTPS; no se encontró un checksum publicado por Microsoft para contrastarlo independientemente. No se desactivaron Hyper-V/VBS ni controles del host. VirtualBox usó NEM/Hyper-V: el primer arranque con 4 CPU quedó en UEFI; con 3 alcanzó Windows Setup. Hay un [incidente upstream similar](https://github.com/VirtualBox/virtualbox/issues/799), sin afirmar haber demostrado la causa. Se retiraron los bloques `LabConfig/Bypass*Check` de la copia local de la plantilla de Oracle, conservando su cabecera GPL; no se omitieron requisitos de Windows 11.

No se instalaron SDK, runtime adicional, VC++ redistribuible ni Guest Additions en el invitado. La línea base comprobó ausentes `Program Files\dotnet`, `System32\vcruntime140.dll` y Guest Additions. La red virtual se desconectó antes de terminar Windows Setup y permaneció desconectada durante todo el smoke. Medio virtual de solo lectura con el ZIP exacto y los ocho fixtures; sin carpetas compartidas, portapapeles compartido ni archivos privados. La cuenta y sus credenciales son sintéticas y quedan únicamente en `.tools/vm-validation`, ignorado por Git.

La plantilla había dejado el teclado en en-US pese al idioma español y el autologon inicial caducó. Se corrigieron teclado e inicio automático de la cuenta de prueba, a petición del usuario, usando el entorno Windows PE de esa misma ISO y una copia independiente del disco: el original se conserva. El intento previo de montar la copia desde el host no se ejecutó al cancelarse UAC. La vía final no requirió elevar el host ni reinstalar Windows. Se usó tableta USB virtual (sin passthrough físico) y el teclado software de VirtualBox para controlar la GUI, sin añadir Guest Additions. Son ajustes del laboratorio, no requisitos ni cambios del producto.

| Comprobación en el candidato exacto | Resultado observado |
| --- | --- |
| Arranque como usuario normal | `isElevated=false`; runtime `coreclr.dll` y Skia/HarfBuzz desde `C:\DDE-Validation\App` |
| DuckDB `a`/`b`, `main.data`, `id` explícito | Claves únicas/completas, esquemas compatibles y aviso de orden de columnas distinto |
| Diff y detalle | 1 añadida (4), 1 eliminada (3), 1 modificada (2), 0 desconocidas; NULL frente a cadena vacía distinguido |
| Exportación JSON | Informe completo en ruta nueva; claves 2/3/4, fecha `2026-01-02`, instante `2026-01-02T10:00:00.0000000Z`, lados ausentes null |
| Repetir destino | Error visible de destino existente; no se anuncia sobrescritura. No se tomó un hash del JSON antes/después de este reintento |
| SQLite | Catálogo/esquema de `a.sqlite` y advertencia de afinidad, completamente offline |
| Parquet | `a.parquet`, `file.data`, incluido `nested · STRUCT("label" VARCHAR, items BIGINT[])`; solo metadatos |
| CSV | `a.csv` leído como texto; clave/diff bloqueados hasta confirmar tipos, sin inferencia automática |
| Cierre/reapertura | Cierre con código 0; nuevo proceso tras reiniciar la VM, con archivos/tablas/claves vacíos |
| Integridad | 8 entradas idénticas antes/después y coincidentes con `fixtures.json`; 331 archivos del paquete idénticos y coincidentes con el manifiesto/hash del ZIP exacto; sin archivos adicionales en ambas carpetas |

El observador usó PowerShell/.NET Framework incluido en Windows para hashes/inventarios, registró la elevación del token y envió únicamente evidencia sintética por el puerto serie virtual; no instaló el SDK ni proporcionó el runtime moderno al producto. Registros privados: `.tools/vm-validation/completed-first-session-serial.jsonl` y `verified-first-session.json`. Se comprobó el manifiesto del paquete incluyendo su hash externo, no solo igualdad antes/después. La evidencia read-only se complementa con las aperturas `READ_ONLY` y pruebas negativas del corpus existente; los hashes por sí solos no prueban ausencia de intentos de escritura.

El ZIP y su `candidate.json` original no se modificaron después del empaquetado. Su `cleanMachineVerified=false` es el estado histórico al crear el candidato; esta sección y los registros posteriores recogen la prueba ya completada. La decisión de licencia propia se resolvió después: MIT, confirmada por el propietario el 06/12/2026. El empaquetador incorpora LICENSE en los candidatos nuevos; este ZIP histórico conserva su hash y no contiene ese nuevo archivo. El candidato final con licencia, la revisión técnica de terceros y la autorización posterior están documentados arriba; este párrafo conserva el contexto histórico. No se extrapola a otra build/hardware, DPI/accesibilidad completos, instalador firmado ni diff de otros formatos. Esta actualización cambia documentación. La suite automática se verifica en CI (58/58 correctos, 0 omitidos en b8c2895); dentro de la VM se ejecutó el smoke del artefacto exacto, sin atribuirle una ejecución de esa suite.

## Gates de publicación y siguiente paso

- [x] Build/regresiones de develop correcto y publicación autocontenida medida.
- [x] ZIP/manifiesto/round-trip y smoke limitado del artefacto exacto en Windows 11 de desarrollo.
- [x] Licencias/avisos suministrados y textos fuente suplementarios incluidos con procedencia/hash.
- [x] Smoke completo del candidato histórico exacto en VM Windows 11 sin SDK/runtime adicional ni VC++ redistribuible instalado; resultados y límites arriba.
- [x] MIT confirmada expresamente por el propietario el 06/12/2026; Copyright (c) 2026 Pablo Viqueira, en LICENSE.
- [x] Candidato final con LICENSE incluido: hashes/round-trip y smoke DuckDB real en VM, cierre 0 e inventarios intactos; ZIP histórico conservado.
- [x] Revisión técnica de atribuciones nativas/redistribución fijada en candidate-license-review.json y THIRD_PARTY_NOTICES.md; alcance limitado y no opinión legal/SBOM de enlace.
- [x] Autorización expresa del propietario para publicar la versión y continuar con los issues/fusiones verificados; no exime de completar la verificación final.

Gates técnicos y decisión del propietario completados para esta distribución experimental. Integrar PR #29 a develop, preparar release/0.1.0 y PR a main, publicar el ZIP exacto y sus checksums como prerelease v0.1.0 y sincronizar main a develop mediante PR. Siguiente issue autorizado: #12, tipos especiales, en una rama/PR propia. Sin auto-merge ni borrado de ramas.
