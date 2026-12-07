# Valores especiales y equivalencia — issue #12

Continuación de v0.1.0; cambios destinados a v0.2.0. No amplía el diff a CSV/Parquet/SQLite ni añade dependencias. Se mantienen .NET 10.0.15, DuckDB.NET 1.5.6.1/DuckDB 1.5.6, Avalonia 12.2.0 y SQLite scanner 5274128; licencias/requisitos offline de [dependencias](DEPENDENCIES.md) sin cambios.

## Política y decisiones

- Comparación nativa por tipo exacto con `IS DISTINCT FROM`. NULL= NULL a efectos de equivalencia; NULL difiere de texto/binario vacío. Una fila ausente es distinta de una fila con celdas NULL. No se convierte desconocido en igualdad.
- FLOAT/DOUBLE: NaN equivale a NaN, +0 equivale a -0; infinitos del mismo signo equivalen, signos opuestos difieren. Es igualdad numérica de DuckDB, no identidad de bits IEEE ni tolerancia. No son claves admitidas.
- DECIMAL: se comparan nativamente tipos idénticos con ancho declarado 1–28 y escala válida. Anchos 29–38 se describen pero se rechazan para muestra, clave y diff, incluso con tablas idénticas o valores pequeños. El `GetValue` del provider fijado usa System.Decimal y puede truncar escalas >28 o fallar por rango; no se publica una salida redondeada. No se castea a DOUBLE ni texto para ocultarlo.
- DATE/TIMESTAMP/TIMESTAMPTZ: solo valores finitos dentro de años 0001–9999, comprobados antes del diff, incluidas tablas idénticas. TIMESTAMP conserva tiempo sin zona a microsegundos. TIMESTAMPTZ compara instantes, se representa mediante DateTimeOffset UTC en las filas de aplicación y se exporta con `Z`. No conserva el nombre de zona ni offset original, información que DuckDB no almacena en ese tipo. TIMESTAMP_NS/MS/S, TIME/TIMETZ/INTERVAL y tipos no enumerados se rechazan, sin truncar nanosegundos.
- BLOB: comparación opaca de bytes, máximo **4096 bytes por celda**. No sirve de clave. Se valida longitud en el motor antes de materializar; las muestras validan las celdas que devuelven. El provider entrega un stream sobre memoria nativa: se copia y cierra antes de avanzar de fila. Las páginas devuelven byte[] propios, válidos después de cerrar lector/sesión. No se interpretan como UTF-8 ni se cargan blobs completos sin límite.
- Texto sigue sin normalización, trim, collation lingüística o equivalencia Unicode. Se mantiene el límite de 4096 caracteres y 32 columnas por lado; páginas UI 50/API hasta 100. No se promete un máximo universal de memoria para cualquier contenido.

El informe sigue identificado como `data-diff-explorer/1`: valores no NULL como strings invariantes, BLOB como Base64 sin prefijo (el tipo BLOB declarado lo distingue de VARCHAR). Un BLOB vacío se exporta como `""`, NULL como null. Se añade `limits.maxBinaryLength=4096` y se explicita la política/encoding. TIMESTAMPTZ conserva el formato UTC con Z; el golden anterior se mantiene salvo metadatos de política/límite. La UI muestra `BLOB base64:` y un offset UTC explícito en el detalle temporal; la vista previa sigue acotada.

Los tipos no admitidos, precisión/rango no representables, claves ambiguas y formatos sin diff bloquean la operación sin sesión/resultado parcial. `unknown=0` solo se emite tras aceptar el contrato y completar la comparación; no se usa para afirmar equivalencia de archivos/formato no evaluados. CSV exige elección de tipos; TIMESTAMP no conserva offsets, para instantes se debe elegir TIMESTAMPTZ.

## Matriz de comprobaciones reales

| Formato | Valores/casos comprobados | Límites y discrepancias |
| --- | --- | --- |
| DuckDB | Diff golden con NaN/NULL, infinitos, ±0, DECIMAL(28,4) extremo, BLOB NULL/vacío/bytes; timestamp microsegundo e instantes con offsets equivalentes | DECIMAL 29/38, fechas infinitas/fuera de rango, TIMESTAMP_NS, clave BLOB y BLOB 4097 rechazados. BLOB 4096 y límites temporales finitos aceptados |
| Parquet | Muestras NaN/±inf, NULL/vacío, DECIMAL(18,2), TIMESTAMP/TIMESTAMPTZ y BLOB; STRUCT con lista/NULL descrito | Anidados y TIMESTAMP_NS: muestra rechazada. Diff de Parquet rechazado. Advertencia explícita sobre posible pérdida de nanosegundos UTC al interpretar con DuckDB |
| CSV explícito | NULL/vacío, NaN/±inf, DECIMAL(18,2), timestamp microsegundo e instante con offset | BLOB no es tipo CSV permitido; ningún encoding binario se infiere. Tipos sin confirmar bloquean identidad; no hay diff CSV |
| SQLite | BLOB 00FF/vacío/NULL, ±inf y timestamp guardado como texto; lectura con afinidad advertida | La preparación mediante sqlite_scanner normalizó NaN a NULL y creó el DECIMAL como VARCHAR `0.10`: no es prueba de decimal SQLite nativo. Para columnas NUMERIC/DECIMAL preexistentes el scanner puede mapear DOUBLE; no se afirma exactitud ni diff SQLite |

Parquet UTC con precisión de nanosegundos no se certifica: DuckDB documenta que su conversión a TIMESTAMPTZ puede perder precisión; no inspeccionamos el metadato crudo ni implementamos comparación anidada. La advertencia no demuestra que todos los archivos tengan esa pérdida. El fixture TIMESTAMP_NS comprobado conserva ese tipo sin zona en metadatos y se rechaza para muestra. La igualdad profunda de STRUCT/LIST, orden de listas y null de contenedor frente a elemento quedan sin contrato; se rechazan, no se serializan para fingir equivalencia.

## Reproducción y evidencia

Desde herramientas preparadas: `./scripts/dev.ps1 test`; CI usa `./scripts/ci.ps1` (preparación separada con red, analizadores, tests y publish). Fixtures exclusivamente sintéticos y directorios temporales propios. Se comparan hashes/inventarios de entradas tras éxito y rechazos; continúan las pruebas negativas de READ_ONLY y ausencia de accesos externos del corpus anterior. El hash por sí solo no prueba ausencia de intentos de escritura.

Validación local del 06/12/2026: `./scripts/dev.ps1 test`, **78/78 pruebas correctas**, 0 omitidas; build Release sin avisos/errores, ejecución de tests 17 s en Windows 11 de desarrollo. La primera matriz detectó el cambio accidental de UTC Z a +00:00 al introducir DateTimeOffset y se corrigió el exportador para conservar Z. El caso SQLite documenta el VARCHAR realmente creado por el scanner, en lugar de atribuirle un decimal nativo.

`SpecialValueTests` cubre el golden completo de filas, bytes después de avanzar/cerrar el lector, límites, precisión, muestras reales por formato y rechazos sin falsos resultados vacíos. `ReportExportTests` conserva el UTC con Z y el resto del corpus. No hay un nuevo flujo GUI que requiera al usuario una prueba manual: los helpers de presentación se ejercitan con los valores reales. La VM de v0.1.0 prueba el artefacto publicado, no estos nuevos binarios. La distribución v0.2.0 se validará en #15.

## Fuentes oficiales contrastadas

- [NULL e IS NOT DISTINCT FROM](https://duckdb.org/docs/1.5/sql/data_types/nulls), [numéricos](https://duckdb.org/docs/1.5/sql/data_types/numeric), [BLOB](https://duckdb.org/docs/1.5/sql/data_types/blob).
- [Timestamps y advertencia Parquet UTC/nanosegundos](https://duckdb.org/docs/1.5/sql/data_types/timestamp).
- Provider fijado: [DecimalVectorDataReader](https://github.com/Giorgi/DuckDB.NET/blob/1.5.6.1/DuckDB.NET.Data/DataChunk/Reader/DecimalVectorDataReader.cs), [StringVectorDataReader y stream BLOB nativo](https://github.com/Giorgi/DuckDB.NET/blob/1.5.6.1/DuckDB.NET.Data/DataChunk/Reader/StringVectorDataReader.cs).
- [Afinidades SQLite](https://duckdb.org/docs/1.5/core_extensions/sqlite), [mapeos de escritura/lectura del scanner fijado](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite_utils.cpp).
