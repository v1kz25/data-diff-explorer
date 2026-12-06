# Lectores locales read-only — issue #6

`LocalSourceReader` ofrece catálogo (hasta 100 tablas físicas), esquema, muestras de 1–25 filas y calidad de una columna clave. Usa `DatasetReference.Format` explícito; no deduce formato por extensión ni acepta SQL. Los archivos CSV/Parquet exponen `file.data`, las bases enumeran tablas físicas reales; se rechazan vistas al leer. No se añade GUI ni se amplía silenciosamente el diff del #4: ese núcleo rechaza formatos distintos de DuckDB hasta su integración posterior. El siguiente issue es #7.

## Formatos y confianza

| Formato | Lectura real | Confianza y límites |
| --- | --- | --- |
| DuckDB | ATTACH READ_ONLY y catálogo/SELECT | Esquema nativo. Solo archivos estáticos del motor probado; no recuperar WAL. |
| SQLite | LOAD de extensión local verificada; ATTACH TYPE SQLITE, READ_ONLY | Tipos por afinidad, no un contrato universal: NUMERIC/DECIMAL pueden mapear a DOUBLE y perder exactitud. Se advierte siempre; valores incompatibles fallan al leerse. Se rechazan WAL/SHM/journal presentes. |
| Parquet | read_parquet de un archivo exacto, sin particionado Hive implícito | Tipos nativos. Los anidados se describen; la muestra rechaza anidados/tipos no soportados. #12 admite BLOB hasta 4096 bytes y advierte la posible pérdida de nanosegundos UTC; ver SPECIAL_VALUES.md. No se recorren directorios, globs o datasets multifichero. |
| CSV | read_csv con header, delimitador/NULL explícitos, auto_detect=false y columns fijadas | Sin esquema explícito, todas las columnas son VARCHAR y la confianza es UnconfirmedCsvText. No se permite validar identidad hasta confirmarlo. Un esquema explícito expresa la elección del usuario; no demuestra que todos los valores sean convertibles antes de escanearlos. |

CSV inicial: UTF-8 (BOM opcional), header obligatorio, delimitador coma/punto y coma/tabulador/barra, marcador NULL de 1–32 caracteres sin controles, comillas o delimitador. Por defecto es `\N`. El header se analiza en C# de forma estricta y acotada (64 Ki caracteres procesados, hasta 128 columnas), incluyendo campos entre comillas, comillas escapadas y delimitadores dentro de nombres. Nombres vacíos o duplicados sin distinguir mayúsculas se rechazan antes de que DuckDB pueda renombrarlos. El esquema explícito debe coincidir con nombres/orden y usar tipos primitivos permitidos, nunca expresiones SQL.

`strict_mode=true`, `ignore_errors=false` y `null_padding=false`: no se saltan ni rellenan filas inválidas. El marcador NULL **sin comillas** es NULL, `""` es vacío y el marcador entre comillas permanece texto (`allow_quoted_nulls=false`). No se infieren formatos locales de fecha ni se normalizan claves. Variantes de codificación, CSV sin header y otros dialectos quedan fuera del contrato inicial.

Las muestras exigen hasta 32 columnas planas primitivas y rechazan texto que exceda 4096 caracteres sin truncarlo; no son una paginación estable ni se garantiza orden entre ejecuciones. No se materializa un dataset completo en C#. El límite de filas no demuestra un límite universal de memoria nativa ante celdas enormes/archivos adversariales. Parquet anidado conserva metadatos pero no obtiene una comparación fiable por esa sola lectura. Los coordinadores fijan UTC para resultados de timestamps; las políticas de fechas especiales y conversiones avanzadas pertenecen a los siguientes issues.

`CheckKeyAsync` rechaza CSV sin confirmar, claves ausentes/floats/anidados, revalida esquema y devuelve Rows/MissingRows/DuplicateGroups. NULL y vacío son ausentes; texto se agrupa en binario C sin normalización. La calidad devuelve `IsValid=false` ante ambigüedad, sin inventar correspondencias. No certifica una identidad durable si la fuente cambia después.

## Seguridad y offline

Rutas absolutas locales únicamente: se rechazan URL/UNC/unidades de red, streams alternativos, enlaces/reparse points en archivo o ancestros y archivos offline que podrían hidratarse. Los ancestros se inspeccionan desde la raíz para rechazar una junction antes de descender por ella. No se cambia configuración de Windows, ACL ni modo desarrollador. Es una defensa inicial; carreras con sustitución externa de rutas y archivos maliciosos necesitan la auditoría de seguridad prevista.

Durante una operación se mantiene un handle FileAccess.Read/FileShare.Read sobre la entrada. Las bases se adjuntan READ_ONLY y se consulta el flag real en duckdb_databases(); CSV/Parquet solo se usan en funciones lectoras. Los coordinadores y temporales están en un directorio privado separado de la fuente, se cierran y limpian también ante fallos. Se configura allowed_paths con **solo el archivo elegido** y se desactiva acceso externo; los otros archivos/red quedan excluidos. No hay descargas automáticas, extensiones comunitarias/no firmadas ni secretos persistentes.

Catálogo/muestras usan SQL interno fijo, valores de parámetros donde la gramática permite y quoting de identificadores tras whitelist de catálogo. ATTACH, LOAD y nombres de tipo de read_csv no admiten el mismo mecanismo de parametrización: las rutas/opciones se validan y escapan como literales, los tipos CSV se limitan a una lista/DECIMAL válida y la extensión se verifica por hash y firma nativa. Se prueban apóstrofos/Unicode y nombres adversariales. Esto no es un sandbox de sistema operativo.

SQLite requiere Windows x64 y DuckDB 1.5.6, extensión versión 5274128, SHA256 `8EA084754E9BA052E072B351E64A52B8DFC9498D1E0A18EF421C2C793C5AF2A1`. `ReaderSetup prepare` es una herramienta de desarrollo con red que ejecuta INSTALL sqlite con cache local `.tools/reader-extensions`; rechaza un binario distinto en vez de actualizar silenciosamente el pin. `scripts/dev.ps1 prepare` la compila/ejecuta después de restore bloqueado. La ejecución de lectores solo hace LOAD del archivo local verificado; ausencia/hash incorrecto produce un error útil. No busca credenciales ni necesita instalar SQLite CLI u otro provider. Se probó un cache vacío/archivo ausente y un binario de hash incorrecto. Licencias ya registradas en [dependencias](DEPENDENCIES.md); coste obligatorio adicional 0 €.

Desktop copia la extensión a `extensions/v1.5.6/windows_amd64` en build/publish para preparar la integración #7. La carpeta local self-contained se publicó y su extensión coincide con el pin. No se han publicado paquetes, tags o releases, y la redistribución pública seguirá necesitando los avisos completos y la decisión de licencia del proyecto.

## Pruebas ejecutadas (01/12/2026)

`scripts/dev.ps1 prepare`, `test` y `publish`: restore bloqueado/build Release correctos sin warnings/errores; **40 tests correctos**, sin tests omitidos. Los tests del lector generan todos sus archivos sintéticos, sin depender de datos privados ni de un servicio durante la ejecución:

- Lectura de catálogo, tipos, muestras y calidad de clave de los cuatro formatos en rutas Unicode con apóstrofos; NULL/vacío y NaN donde se preserva. SQLite prepara NaN como NULL deliberadamente, sin afirmar soporte nativo de NaN.
- Entradas marcadas ReadOnly mediante atributos de **los fixtures**, hashes e inventario íntegros después; handles liberados. No se modifican ACL del usuario.
- Archivos corruptos y bloqueo exclusivo en cada formato: fallo explícito y entradas intactas. CSV corrupto usa header con comillas sin cerrar; otros formatos, contenido sin magic válido.
- CSV no confirmado impide validar clave; headers duplicados, nombres/orden de mapping incorrectos y tipos SQL adversariales rechazados. Header con comas/comillas, delimitador punto y coma, marcador quoted/unquoted y vacío comprobados.
- Valores numéricos incompatibles en CSV fallan sin saltar filas. Texto excesivo en muestra se rechaza; Parquet STRUCT/LIST solo se describe y su muestra falla explícitamente.
- SQLite sin extensión o con hash distinto falla sin descargar. WAL sintético presente se rechaza conservándolo. Tabla no existente/identificador adversarial, límite de muestra y cancelación previa comprobados.

Se mantienen los 25 tests anteriores del núcleo/schema/app. Los tests no pretenden cubrir todos los dialectos CSV, tipado dinámico SQLite arbitrario, FTS/tablas virtuales, ACL complejas, archivos activos con WAL real ni carreras de filesystem. Tampoco se modificó Windows para crear symlinks o permisos especiales; el rechazo de reparse points se implementa pero esos escenarios no se dan por ejecutados. No hace falta prueba manual de GUI para #6 porque los nuevos lectores aún no están conectados a la ventana.

Fuente oficial para las afinidades y límites de SQLite: [documentación DuckDB 1.5](https://duckdb.org/docs/1.5/core_extensions/sqlite). La matriz probada del spike permanece como evidencia histórica, separada del soporte integrado en la aplicación.

Actualización #12: [matriz real de valores especiales](SPECIAL_VALUES.md), BLOB acotado y separado de memoria nativa, precisión/rango rechazados antes de devolver muestras, UTC explícito y límites de la preparación SQLite. No amplía el diff a otros formatos.
