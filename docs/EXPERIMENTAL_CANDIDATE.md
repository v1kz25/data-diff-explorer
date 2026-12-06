# Candidato experimental local — issue #11 (en revisión)

Este trabajo prepara el producto existente para revisar su distribución; **no aprueba una prerelease pública**, no crea tags ni avanza a #12. El propietario confirmó MIT el 06/12/2026 y se añadió LICENSE al código del proyecto. La preparación está en una rama feature/11 desde develop. La PR de release hacia main debe esperar los gates de abajo; esta PR de preparación va a develop y queda en borrador mientras falten la revisión final de redistribución y el candidato con licencia incluida.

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

`third-party/` reúne metadata, hashes de paquetes, licencias/avisos proporcionados por los NuGet y 39 textos suplementarios oficiales fijados por commit/hash. Incluye los avisos del runtime .NET y los nativos Skia/HarfBuzz/ANGLE. El manifiesto enumera SHA256/tamaño de todos los archivos excepto él mismo; su propio hash se registra fuera en candidate.json. Se comprueba cada archivo después de extraer el ZIP a una carpeta nueva. Eso verifica integridad del artefacto exacto, **no** reconstrucciones byte a byte idénticas entre máquinas (timestamps ZIP/imagen del SDK pueden variar).

## Artefacto local medido y comprobado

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

El ZIP y su `candidate.json` original no se modificaron después del empaquetado. Su `cleanMachineVerified=false` es el estado histórico al crear el candidato; esta sección y los registros posteriores recogen la prueba ya completada. La decisión de licencia propia se resolvió después: MIT, confirmada por el propietario el 06/12/2026. El empaquetador incorpora LICENSE en los candidatos nuevos; este ZIP histórico conserva su hash y no contiene ese nuevo archivo. Antes de publicar hace falta generar y verificar el candidato con la licencia incluida, completar la revisión de terceros y obtener aprobación de publicación. No se extrapola a otra build/hardware, DPI/accesibilidad completos, instalador firmado ni diff de otros formatos. Esta actualización cambia documentación. La suite automática se verifica en CI (58/58 correctos, 0 omitidos en b8c2895); dentro de la VM se ejecutó el smoke del artefacto exacto, sin atribuirle una ejecución de esa suite.

## Gates de publicación y siguiente paso

- [x] Build/regresiones de develop correcto y publicación autocontenida medida.
- [x] ZIP/manifiesto/round-trip y smoke limitado del artefacto exacto en Windows 11 de desarrollo.
- [x] Licencias/avisos suministrados y textos fuente suplementarios incluidos con procedencia/hash.
- [x] Smoke completo del candidato exacto en VM Windows 11 sin SDK/runtime adicional ni VC++ redistribuible instalado; resultados y límites arriba.
- [x] MIT confirmada expresamente por el propietario el 06/12/2026; Copyright (c) 2026 Pablo Viqueira, en LICENSE.
- [ ] Generar y verificar el candidato final con LICENSE incluido, conservando el ZIP histórico ya probado.
- [ ] Revisión final de atribuciones nativas/redistribución: el inventario fuente es conservador, no una SBOM verificada del enlace de cada DLL. `thirdPartyAuditComplete=false` sigue visible; no se presenta como auditoría legal final.
- [ ] Aprobación explícita de versión, tag/release y distribución pública, después de resolver los anteriores.

El #11 permanece abierto y la PR de preparación en borrador; no se fusiona como criterio completado ni se empieza #12 mientras falten estas validaciones/decisiones. Tras validarlas, preparar la rama release y PR a main según Gitflow; publicar solo tras aprobación específica y sincronizar a develop mediante otra PR. No hay auto-merge, borrado de ramas ni tags/releases automáticos.
