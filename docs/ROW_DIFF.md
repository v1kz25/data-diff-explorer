# Núcleo de diff paginado — issue #4

Solo Core, tests y benchmark; no implementa revisión visual, exportador ni nuevos lectores. Consume dos `DatasetSchema` del #3 y un `KeyMapping` explícito. El lector integrado actualmente es DuckDB; SQLite/CSV/Parquet se probaron en el spike, pero sus adaptadores de aplicación corresponden al #6.

Actualización #12: el [contrato actual de valores especiales](SPECIAL_VALUES.md) añade BLOB acotado y representación UTC explícita, limita DECIMAL a 28 dígitos y rechaza fechas fuera de 0001–9999. El resto de este documento conserva contrato/mediciones históricos de #4.

## Contrato inicial (histórico #4)

`await RowDiffSession.CreateAsync(left, right, mapping, token, progress)` vuelve a comprobar esquema, tabla física y calidad de claves dentro de una transacción. No confía en un descriptor antiguo o fabricado. Rechaza claves NULL/vacías, duplicadas, flotantes o de tipos distintos; no empareja arbitrariamente ni convierte tipos. La clave es una columna por lado; sus nombres pueden diferir. El resto de nombres/tipos debe coincidir exactamente, independientemente de orden y declaración de nulabilidad.

Límites explícitos: máximo 32 columnas planas por lado, texto de hasta 4096 caracteres por celda y páginas de 1–100 diferencias (50 por defecto). Solo tipos numéricos, booleanos, VARCHAR, DATE y TIMESTAMP/TIMESTAMPTZ enumerados en el código. BLOB, anidados, tipos especiales e infinitos de fecha/timestamp se rechazan; no se truncan silenciosamente. Claves compuestas y políticas avanzadas quedan fuera de este contrato. No se afirma un techo universal de RAM para cualquier combinación de celdas dentro de esos límites.

La igualdad de valores usa `IS DISTINCT FROM`: NULL difiere de vacío, NaN sigue la semántica exacta de DuckDB (NaN=NaN), los decimales/enteros se comparan nativamente y los TIMESTAMPTZ por instante. Para texto se elige explícitamente collation `C`/BINARY en comparación, agrupación y ordenación, incluso si una columna declara NOCASE: mayúsculas, acentos y formas Unicode distintas no se normalizan. Es la política fija de esta API y deberá presentarse al conectar la UI. [Documentación oficial de collations](https://duckdb.org/docs/1.5/sql/expressions/collations).

## Estrategia y paginación

Un coordinador DuckDB en un directorio temporal privado adjunta las fuentes READ_ONLY. Si son la misma ruta normalizada, se reutiliza el adjunto. Se consulta `duckdb_databases().readonly` para confirmar el modo. Se validan tablas mediante catálogo parametrizado e identificadores citados por separado. DuckDB 1.5.6 rechazó `ATTACH $path`; la ruta local validada se expresa como literal con apóstrofos duplicados y alias internos citados. Tests cubren rutas Unicode con apóstrofos e identificadores con puntos/comillas/punto y coma.

El FULL OUTER JOIN sobre la clave clasifica Added/Removed/Modified. Se materializan **solo las diferencias**, con sus valores antes/después, tipo nativo de clave y un ordinal estable calculado por `row_number() over(order by key)`. Todo ese trabajo ocurre dentro del motor; no se carga el dataset en una colección C#. El resultado puede ocupar disco proporcional a las diferencias. El coordinador escribe únicamente en su propio directorio, con `memory_limit=256MB`, 2 threads y hasta 1 GB de spill; ese límite de spill no incluye el tamaño de la base de trabajo persistida durante la sesión. Falta de espacio/memoria produce error y limpieza, no un resultado parcial exitoso.

Tras COMMIT se desacoplan las fuentes. Los valores del resultado permanecen estables aunque otro proceso cambie las entradas después; se comprueba con un test que modifica deliberadamente un fixture tras crear la sesión. Las fuentes deben permanecer estáticas durante la creación: no se garantiza una instantánea temporal simultánea entre dos archivos que estén cambiando externamente, ni recuperación de WAL activo.

`ReadPageAsync(cursor, size, token)` consulta `position > cursor.After ORDER BY position LIMIT size`. C# recibe como máximo una página, con diccionarios read-only antes/después (ausente el lado que no existe). Los objetos preservan los tipos que devuelve el provider; no son todavía un contrato de exportación. El cursor incluye el GUID de sesión y se rechazan cursores ajenos o fuera de rango. Repetir un cursor devuelve la misma página. Las consultas y Dispose se serializan dentro de cada sesión; sesiones diferentes tienen espacios independientes. Los tiempos de páginas no son constantes garantizados: filtros/ordenación del motor siguen teniendo coste.

`Summary` tiene conteos exactos y `IProgress<DiffStage>` informa Validating/Materializing/Ready, sin porcentajes inventados. La cancelación registra `DuckDBCommand.Cancel`, que [en el provider fijado llama a Interrupt](https://github.com/Giorgi/DuckDB.NET/blob/1.5.6.1/DuckDB.NET.Data/DuckDBCommand.cs). Si se cancela la creación, no se entrega sesión y se elimina su espacio. Cancelar una página no avanza estado; se puede reintentar el cursor. `await using`/`DisposeAsync` libera y elimina el resultado. La limpieza verifica ruta absoluta, padre temporal y ausencia de enlace en la raíz antes del borrado recursivo del directorio generado. No hay persistencia de sesiones ni recuperación tras un crash en este issue.

## Seguridad y pruebas ejecutadas

Auto-install/auto-load, extensiones no firmadas/comunitarias y secretos persistentes están desactivados. El acceso externo solo permanece habilitado durante los ATTACH internos; se desactiva antes de consultas sobre fuentes y resultados. No se acepta SQL del usuario ni rutas remotas. Es configuración de aplicación, no un sandbox frente a archivos maliciosos.

Suite completa del 01/12/2026: **25 tests correctos**, build Release con 0 warnings/errores. La referencia pequeña se contrastó directamente: claves 2 (modificada NULL→vacío), 3 (eliminada), 4 (añadida) y 5 (modificada), sin diferencia falsa por NaN en id=1. Se comprueban valores antes/después, orden y cobertura completa con páginas de tamaño 1, reintento de cursor y página final vacía.

Otros casos: dos archivos separados y tablas del mismo archivo, vacíos/solo clave, columnas reordenadas, mapping de nombres distintos, BIGINT>2^53, DECIMAL, timestamps/offsets, collation NOCASE bajo política binaria, duplicados/NULL, esquemas obsoletos, texto excesivo/anidados, identificadores adversariales, cursor ajeno, límites de página, sesión cerrada y cancelación/reintento. La cancelación se provoca con 1 millón de filas por lado al comenzar la materialización; retorna OperationCanceledException y se comprueba hash, liberación del archivo y ausencia de nuevos directorios de sesión.

Los hashes e inventarios coinciden tras las comparaciones de fixtures; fuentes separadas admiten handles de lectura exclusivos mientras el resultado sigue abierto. El benchmark añade FileSystemWatcher sobre entradas, sin eventos observados. Un hash o watcher no demuestra por sí solo ausencia absoluta de intentos de escritura: se contrasta el flag real READ_ONLY, las consultas usadas y las negativas de escritura ya probadas en #1. No se ha hecho auditoría de syscalls, escritorio con otro equipo ni fuentes activas con WAL. No hace falta prueba manual del usuario para este núcleo sin UI.

## Benchmark reproducible y límites de la medición

Tras `./scripts/dev.ps1 prepare` y `./scripts/dev.ps1 test`:

```powershell
.\.tools\dotnet\dotnet.exe .\tools\RowDiffBenchmark\bin\Release\net10.0\RowDiffBenchmark.dll 1000000
```

El benchmark es una herramienta de desarrollo, no un comando de la app. Acepta 10000–2000000 filas por lado, genera exclusivamente dos bases sintéticas y guarda hashes/tamaños/reporte en `tools/RowDiffBenchmark/artifacts/<UTC>`. No necesita red tras la preparación. Esos artefactos se conservan para inspección y se ignoran en Git. La evidencia seleccionada está en [row-diff-1m.json](evidence/row-diff-1m.json).

Equipo medido: Windows 11 Home build 26300 x64, Ryzen 5 3600 (6 núcleos/12 hilos), RAM visible 25.676.767.232 bytes (~23,9 GiB), runtime .NET 10.0.15. Cada archivo DuckDB tiene 1.000.000 filas y mide 6.565.888 bytes. Sus cadenas repetitivas comprimen bien; no representan una distribución arbitraria.

| Medición (01/12/2026) | Resultado |
| --- | ---: |
| Altas / bajas / modificaciones | 1 / 1 / 999.999 |
| Crear snapshot y conteos, con validaciones | 1.878,270 ms |
| Diez primeras páginas de 100 + última de 50 | 93,585 ms |
| Working set inicial | 47.566.848 bytes |
| Pico residente muestreado | 316.272.640 bytes |
| Pico privado muestreado | 294.666.240 bytes |
| Pico gestionado .NET muestreado | 2.810.352 bytes |
| Pico de archivos de trabajo muestreado | 13.132.678 bytes |
| Hashes / eventos / limpieza | iguales / ninguno observado / completada |

Stopwatch excluye generación/hashing; el intervalo de creación incluye validación y materialización/conteos. La memoria y espacio de trabajo se muestrean cada 20 ms durante creación y páginas; pueden escaparse picos. Memoria privada, residente y gestionada miden conceptos distintos; la última excluye el motor nativo. El pico de vida del proceso puede incluir la generación. Los archivos recién generados probablemente estén en caché del SO; no hay prueba de caché fría ni medición estadística.

El harness falla si este fixture supera 128 MiB gestionados o 768 MiB residentes muestreados, si los conteos/cobertura probada no coinciden, cambian fuentes o queda trabajo. No es una promesa de consumo universal. La validación no recorre todas las páginas del millón de diferencias: recorre las diez primeras y la última; la cobertura integral de paginación se prueba en fixtures pequeños. No ejecutar otras sesiones del benchmark en paralelo: el muestreo de directorios temporales por prefijo podría sumar su espacio.

No hay nuevas dependencias externas ni coste obligatorio. Siguiente paso: lectores read-only del #6, manteniendo el #4 como núcleo; la revisión UI del diff corresponde al #8, y la exportación al #9.
