# Informe local estable — issue #9

Después de comparar tablas DuckDB planas compatibles, la pestaña Diferencias permite escribir la ruta absoluta de un **nuevo** archivo `.json` y pulsar Exportar JSON. Se exporta el snapshot completo que ya se revisa, independientemente de la página visible; no se vuelven a abrir las entradas. El informe contiene valores del diff, por lo que su creación y cualquier uso posterior deben ser decisiones explícitas del usuario. La aplicación no lo envía a ningún servicio.

Se elige solo JSON como formato mínimo: conserva NULL frente a cadena vacía/fila ausente, tipos nativos y Unicode sin las ambigüedades de CSV, precisión numérica de hojas de cálculo o fórmulas ejecutables. No se implementa ni promete CSV en este issue. `System.Text.Json` forma parte de .NET 10; no hay nuevas dependencias ni coste obligatorio.

## Contrato `data-diff-explorer/1`

Orden fijo de propiedades, UTF-8 sin BOM, indentación fija y orden estable de filas por ordinal del snapshot. La misma sesión exportada con el runtime fijado produce los mismos bytes, también bajo culturas es-ES/en-US. No se incluyen fecha de exportación, GUID de sesión, rutas, usuario, SQL ni trazas. Los nombres de tablas/columnas y valores del diff son parte necesaria del informe.

- Resumen exacto added/removed/modified, unknown=0 solo tras evaluar el contrato admitido.
- Esquemas nativos de ambos lados, mapping explícito de clave y evidencia recogida durante la creación: filas, claves ausentes y grupos duplicados (ambos últimos deben ser cero). No se inventan claves.
- Cambios de esquema y aviso de orden físico distinto; no se elimina esa información al ordenar las propiedades de los snapshots.
- Filas con posición, categoría, clave y objetos before/after. Un lado ausente es JSON null; una celda NULL también es null dentro de su objeto, y una cadena vacía es `""`.
- Todos los valores no NULL se codifican como **strings**, interpretables por el tipo nativo declarado en `columns`. Así BIGINT/HUGEINT/DECIMAL no pasan por double/JSON JavaScript y NaN/Infinity son strings válidos, sin tokens JSON numéricos inválidos. BOOLEAN usa `true`/`false` como strings. DATE es `yyyy-MM-dd`; TIMESTAMP usa O sin zona y TIMESTAMPTZ lleva UTC explícito. DuckDB ya fija UTC en el coordinador; no se afirma conservar el offset de presentación original.
- Contenido de texto, nombres Unicode, comillas, saltos y controles se escapan con el encoder predeterminado de JSON, sin concatenar JSON manualmente. Texto que parezca fórmula permanece dato de JSON; no se transforma el contenido original.

Es un formato inicial versionado, no un contrato de proyecto/importación universal (#16). La reproducibilidad de bytes se afirma para la versión/runtime probados, no entre implementaciones o versiones arbitrarias del serializador. No hay normalización, tolerancias, soporte de anidados ni nuevos formatos de diff.

## Límites, salida y fallos

Máximo 100.000 diferencias **completas** y 256 MiB de salida; se rechaza superar cualquiera de ellos, sin publicar un reporte truncado. Siguen vigentes los límites Core de 32 columnas por lado y 4096 caracteres de texto y 4096 bytes BLOB por celda (#12). La API lee páginas de 50 y hace flush por fila para no acumular el informe entero en C#. El stream de salida comprueba el límite real de bytes antes de escribir cada bloque. No se afirma un techo universal de memoria o tiempo para cualquier contenido dentro del contrato.

Ruta absoluta local, extensión `.json`, directorio existente. Se rechazan UNC/red, streams alternativos y ancestros enlazados/reparse/offline. No se crean carpetas automáticamente. Entradas y espacio de trabajo quedan excluidos como destino, incluso si una base original lleva extensión `.json`. Un destino existente nunca se sobrescribe; hardlinks/enlaces existentes tampoco se abren para escritura.

Se crea únicamente un temporal aleatorio propio en el directorio de salida mediante CreateNew/FileShare.None. Tras cerrar y completar el JSON se renombra al destino con overwrite=false; si otro proceso crea ese nombre durante la exportación, falla conservándolo. Cancelación/error/límite eliminan solo el temporal creado por esa operación. No se entrega un nombre final para un reporte incompleto. La publicación por renombrado no equivale a garantía de durabilidad ante corte eléctrico/crash. Un crash puede dejar un temporal huérfano; su recuperación y carreras adversariales de sustitución de directorios pertenecen a la auditoría posterior, no se afirma sandbox del SO.

La UI conserva la página/snapshot si falla o se cancela exportar, deshabilita cambios durante la operación y permite Cancelar operación. Cerrar espera la cancelación/limpieza antes de liberar el snapshot. Se informa el número de filas exportadas por etapas, sin porcentajes temporales inventados.

## Verificación

`scripts/dev.ps1 test` tras la corrección: build Release sin avisos/errores, 57 tests correctos, 0 fallidos/omitidos; `scripts/dev.ps1 publish` completado para win-x64 self-contained. Fixtures sintéticos y referencia [golden](../tests/DataDiffExplorer.Tests/Fixtures/report-v1.golden.json), comparada semánticamente; dos exportaciones bajo culturas distintas coinciden byte a byte. Casos: altas/bajas/NULL→vacío, columnas reordenadas, cambios de nulabilidad, Unicode/emojis/comillas/saltos/texto parecido a fórmula, NaN/±Infinity, BIGINT>2^53, decimal exacto, DATE ISO y timestamps microsegundos/UTC.

Se prueban destinos existentes y bases originales con extensión `.json`, rutas no admitidas y espacio de trabajo; destino creado durante exportación; cancelación durante streaming y reintento; rechazo de 100.001 diferencias antes de crear salida; límite real de 256 MiB con 200 filas/31 textos de control por lado de 4096 caracteres (el JSON escapado supera el límite). Entradas conservan hashes e inventario; errores/cancelación no dejan temporales ni nombre final parcial. No se simulan disco lleno, ACL complejas, crash o sustitución maliciosa de directorios.

Smoke Windows 11 mediante computer-use, 04/12/2026: `a.duckdb`/`b.duckdb` del spike, `main.data/id`, 1 alta/1 baja/1 modificación. Ruta nueva en `.tools/ui-smoke-9/report-20261204.json`: botón habilitado solo tras resultado+ruta, exportación completa y JSON parseable. Repetir la misma ruta mostró error legible; SHA256 del informe siguió `769859A14089A9C392D03F5FEBF0EA447A0F49780B8453BD137FDA9BE7A02EFE`. Ese smoke detectó el formato inicial de fecha con barras y ausencia de sufijo UTC en TIMESTAMPTZ; se corrigieron después y se añadieron aserciones exactas en los tests. El hash corresponde al archivo anterior a esa corrección, conservado como evidencia histórica, no al formato final corregido. No se afirma una segunda exportación visual tras corregirlo; la escritura de los valores finales está comprobada mediante tests reales del mismo exportador.

Hashes de entradas antes/después: a=`6694AF9AF00F2EA9421B9E30735DE2D551CEA31C334BBD0B408E074FBB66F374`, b=`B5B2ED6BC3AB44B92DE439E7300436CBE8358CFD7ACF1DEEBC2DFB68A4D7CD8B`. Se contrasta con modo READ_ONLY y pruebas negativas previas, no se usa el hash como única prueba. No se publican capturas ni datos privados. El cierre se verifica con la ventana de prueba; no queda smoke del usuario necesario para este alcance.

Reproducir: `scripts/dev.ps1 test` y `scripts/dev.ps1 run`; elegir entradas sintéticas, tabla/clave, validar y comparar. En Diferencias escribir una ruta nueva local existente en su carpeta, terminada en `.json`. Abrir el JSON como datos (no ejecutarlo), comprobar conteos y repetir para verificar no sobrescritura. Comando directo si PowerShell bloquea scripts: ver [desarrollo](DEVELOPMENT.md).

Referencias oficiales: [Utf8JsonWriter](https://learn.microsoft.com/dotnet/api/system.text.json.utf8jsonwriter?view=net-10.0), [CreateNew](https://learn.microsoft.com/dotnet/api/system.io.filemode?view=net-10.0), [File.Move sin sobrescritura](https://learn.microsoft.com/dotnet/api/system.io.file.move?view=net-10.0). Siguiente issue: #10, CI y regresiones read-only con recursos gratuitos.

Actualización #12: [política de valores especiales](SPECIAL_VALUES.md). BLOB se exporta como Base64 en un string, vacío distinto de NULL; maxBinaryLength=4096 figura en limits. DECIMAL se limita a ancho 28 para evitar pérdida en el provider. TIMESTAMPTZ conserva UTC con Z. El golden anterior se actualiza solo en metadatos y hay un golden nuevo para los valores especiales.

Actualización #16: [contrato público y reglas de compatibilidad/deprecación](CONTRACTS.md). Se conservan los formatos de informe/perfil existentes y se congelan fixtures históricos; no se implementa un importador de informes ni una migración silenciosa.
