# Contratos públicos y compatibilidad — issue #16

Este documento fija el contrato previsto para v1.0.0 del producto local Windows 11 x64. No publica v1.0.0 ni amplía formatos. La versión distribuida actual es v0.2.0 experimental; seguridad, distribución y candidato estable se completan por separado en #17–#19.

## Superficie estable y alcance

El contrato público comprende la semántica de comparación, el JSON de informe `data-diff-explorer/1`, el perfil JSON `version: 1` con política `typed-exact-v2`, y las decisiones visibles ante errores/cambios. Los assemblies Core/Desktop no se distribuyen como SDK/NuGet ni prometen ABI o firmas C# estables. Cursores, snapshots, temporales, textos traducidos de mensajes, presentación/orden de controles y bytes ZIP no son un formato de proyecto persistente.

| Operación | Contrato inicial |
| --- | --- |
| Lectores | CSV/Parquet/SQLite/DuckDB locales: catálogo físico, esquema, muestra acotada y clave explícita |
| Diff de filas | Exclusivamente dos tablas DuckDB planas compatibles, claves completas/únicas y tipos exactos |
| Revisión | Snapshot nuevo, conteos globales/filtrados separados, páginas de hasta 50, anterior/siguiente por orden estable |
| Informe | Snapshot completo, incluso con filtros de revisión activos; no vuelve a abrir fuentes |
| Perfil/proyecto | Configuración DuckDB con rutas/tablas/claves/esquema/evidencia, sin filas ni snapshot, carga sin abrir fuentes |

CSV exige esquema explícito antes de validar identidad; no se infieren tipos. SQLite advierte afinidad y posible pérdida de exactitud. Parquet anidado admite descripción, no muestras/diff anidados; timestamps UTC nanosegundos pueden perder precisión en el lector. Esas capacidades de lectura no son equivalencia ni diff de filas para otros formatos.

## Claves, esquema y valores

Una columna clave explícita por lado, con nombres que pueden diferir, mismo tipo nativo exacto admitido: enteros con/sin signo, DECIMAL declarado de hasta 28 dígitos, VARCHAR, DATE, TIMESTAMP o TIMESTAMPTZ. Sin claves flotantes, BLOB, anidadas, compuestas, inferidas, hashes sustitutivos, casts ni normalización. NULL y VARCHAR vacío son clave ausente; espacios no se recortan. Duplicados se cuentan como grupos de valores con más de una fila, no como cantidad de filas sobrantes; cualquier ausencia/grupo duplicado bloquea el diff completo, sin emparejamiento arbitrario. Tabla vacía con esquema compatible es válida y puede producir un resultado vacío fiable.

Texto de claves y valores usa comparación binaria C aunque la columna nativa declare NOCASE. Nombres de columnas no clave se emparejan por nombre exacto; se informan orden y nulabilidad distintos. Para diff deben coincidir tipos y conjunto de columnas no clave, sin casts. Cada ejecución revalida esquema, valores y calidad de claves; una validación previa no autoriza confiar indefinidamente en un archivo.

El [contrato detallado de valores](SPECIAL_VALUES.md) se mantiene: NULL distinto de vacío; NaN=NaN, ±0 equivalentes, infinitos por signo, BLOB binario; DECIMAL ancho 1–28 para evitar pérdida del provider; fechas/timestamps finitos 0001–9999, TIMESTAMP sin zona e instantes TIMESTAMPTZ en UTC sin conservar la zona/offset original. Fechas infinitas, intervalos/TIME y precisiones temporales no admitidas/anidados se rechazan. No hay tolerancia numérica, normalización Unicode, reglas locales de fecha ni interpretación de texto como código.

Añadida significa clave solo a la derecha; eliminada, solo a la izquierda; modificada, clave a ambos lados con algún valor no clave distinto. Sin cambio no produce fila. Orden estable por clave binaria del snapshot con posiciones únicas; filtros conservan ese orden. Un cursor pertenece a sesión/filtro exactos y no persiste entre aperturas.

## Desconocido, advertencias, elecciones y fallos

`unknown=0` solo se publica en el informe/snapshot tras validar todo el contrato soportado. Antes de completar o ante archivo/campo no admitido, corrupción, claves ambiguas, fallo de lectura o cancelación **no existe un resumen exitoso**: no se convierte en cero diferencias ni se omiten filas malas. No se entrega un diff parcial con un supuesto conteo de desconocidas. El diagnóstico de claves puede mostrar cantidades sin certificar un diff.

| Situación | Respuesta |
| --- | --- |
| Clave ausente/duplicada, esquema/tipos incompatibles, precisión/rango fuera del contrato | Rechazo del diff; revisar fuentes/configuración |
| CSV sin tipos, SQLite por afinidad, Parquet UTC nanosegundos/anidados | Advertencia y límites de inspección; no habilita diff no validado |
| Perfil con hash/tamaño distinto, mismo esquema/motor/política | Bloqueo por defecto; elección explícita por intento para datos actuales, sin omitir revalidación |
| Perfil con esquema/motor/política/versión distintos | Rechazo, sin migración silenciosa ni aceptar como mero cambio de contenido |
| Destino existente/entrada/workspace, ruta remota/dispositivo/stream, permisos/bloqueo/WAL/journal | Rechazo, sin sobrescribir ni borrar auxiliares ajenos |
| Cancelar comparación | Sin resultado parcial; limpieza del workspace propio |
| Cancelar filtro/página/informe | Conserva snapshot y vista anterior; sin informe final parcial |

Categorías técnicas Core: `ArgumentException`/`NotSupportedException` para contrato no admitido; `AmbiguousKeyException` con evidencia para claves; `IOException` (incluidos archivo/carpeta ausentes), `UnauthorizedAccessException` o error nativo para lectura/escritura; `OperationCanceledException` para cancelación. La UI presenta un mensaje útil y recupera disponibilidad. El texto exacto, subtipo de error del SO/provider y trazas no son API estable; no analizar mensajes para automatizar decisiones. Fallos inesperados no se transforman en éxito vacío. Mejoras de diagnóstico/seguridad se auditan en #17.

## Informes v1 y datos anteriores

[Formato de informe](LOCAL_REPORT.md): UTF-8 sin BOM, objeto raíz con `reportFormat`, `valueEncoding`, `policy`, `limits`, `left`, `right`, `columnOrderChanged`, `schemaChanges`, `summary` y `rows`. Fuentes describen tabla/clave/columnas/evidencia, sin rutas ni SQL. Cada fila incluye posición, categoría, clave como string y before/after; lado ausente null, celda NULL null y vacío string vacío. Los valores no NULL son strings invariantes interpretados con el tipo declarado; BLOB Base64, fechas ISO, TIMESTAMPTZ UTC Z. No interpretar identificadores, texto o strings parecidos a fórmulas como código.

Los consumidores de v1 deben validar los campos que usan, interpretar valores por tipo y tolerar campos adicionales desconocidos de informe. `policy` y `valueEncoding` son descripciones humanas, no identificadores para igualdad literal; el perfil sí tiene un identificador de política estricto. Orden de propiedades/indentación y bytes exactos solo se reproducen con versión/runtime fijados; para intercambio usar significado JSON y orden/posición de filas. Una futura semántica incompatible debe usar nuevo identificador de formato y documentación/migración explícitas; no reinterpretar informes existentes.

v0.1.0 y v0.2.0 ya publicaron `data-diff-explorer/1`: #12 amplió las descripciones y añadió `limits.maxBinaryLength`; sus filas/tipos/campos existentes se conservan para entradas del contrato original. Se congelan ambos goldens desde los tags publicados y se contrastan con exportación real actual, sin actualizar los históricos al cambiar el exportador. El contrato no promete que un consumidor externo que compara descripciones literalmente o rechaza campos adicionales siga funcionando; esa variación histórica queda documentada. No se añade importador/ejecutor de informes; los informes antiguos siguen siendo datos JSON autónomos, no perfiles.

Correcciones justificadas desde v0.1: el provider podía perder exactitud con DECIMAL ancho >28, ahora rechazado; se rechazan temporales no representables y se hace UTC explícito. No hay migración fiable que recupere precisión ya perdida: conservar el archivo original y volver a comparar fuentes válidas, sin inventar datos. Los ZIP publicados permanecen inmutables.

## Perfiles v1 y migración

[Formato de perfil](PROFILES.md): version 1 + policy typed-exact-v2 + engine real DuckDB/source_id/provider. No existían perfiles en v0.1.0; v0.2.0 introduce este contrato. Se conserva el formato y aceptación de perfiles v0.2.0 con el motor/política fijados. No se requiere reescribirlos por el número de versión de la aplicación. Load lee solo JSON acotado y resuelve rutas respecto del perfil; no abre fuentes. Versiones desconocidas, propiedades extra/duplicadas/incompletas y rutas no locales se rechazan sin reescribir.

Un motor distinto puede permitir inspeccionar la configuración pero bloquea ejecución hasta revisar compatibilidad y crear un perfil nuevo. No se promete intercambiar bases DuckDB de versiones arbitrarias del motor: el formato del perfil no convierte bases ni sus temporales. Si una futura migración se implementa, debe ser explícita, con versión origen/destino, pruebas y salida nueva sin sobrescribir el perfil anterior; conservar evidencias originales y pedir una decisión cuando cambie la semántica. Actualmente no hay migrador ni conversión de version 0 imaginaria.

Rutas relativas/absolutas y tablas/columnas/hashes son metadatos: revisar antes de compartir. SHA256/tamaño identifican contenido físico observado, no firma, identidad del archivo o autoría. Cargar no certifica que las fuentes existan; solo reejecución explícita vuelve a abrir, hashear y validar. Aceptar cambios no actualiza la evidencia base guardada. No persisten filtros, filas ni sesión, ni se abren archivos automáticamente al iniciar.

## Límites comprometidos

Hasta 100 tablas físicas por catálogo; muestra Core 1–25 filas; diff 1–32 columnas por lado; texto hasta 4096 caracteres Unicode (length nativo) y BLOB 4096 bytes; clave exacta de tipos anteriores; páginas Core 1–100 y UI 50 (lookahead interno hasta 101); búsqueda literal VARCHAR 256 unidades UTF-16. Perfil máximo 256 KiB y profundidad 16, nombres 1024, tipos 128 y rutas 4096 caracteres. Informe completo máximo 100.000 diferencias y 256 MiB; superar se rechaza sin truncar.

Nota de unidades: el límite nativo de texto se comprueba con `length` de DuckDB (caracteres Unicode); la búsqueda .NET usa `string.Length` (unidades UTF-16). El límite de texto se interpreta con la comprobación nativa, no como un techo de bytes o elementos visuales. La formulación abreviada en guías no implica igualdad de esas unidades para emojis.

Workspace separado, memoria de motor 256 MB, 2 threads, temporales 1 GB; no son límites de proceso completo o entrada ni promesas de tiempo/RAM para cualquier dataset. No se fija máximo universal de filas de entrada; solo se publican tamaños/hardware medidos. Temporales/snapshot se eliminan al cerrar normalmente, no se promete recuperación de crash. Sin conexiones remotas, auto-install/autoload de extensiones ni servicios externos en ejecución. Hashes se complementan con READ_ONLY/configuración y negativos de escritura, no bastan como prueba aislada.

## Versionado y deprecación

Se adopta [SemVer 2.0.0](https://semver.org/lang/es/) para la superficie pública anterior desde 1.0.0: parche para correcciones compatibles, menor para adiciones compatibles, mayor para cambios incompatibles. Versiones de aplicación, formato de informe, formato/política de perfil y motor son dimensiones distintas; una versión nueva de aplicación no autoriza reinterpretar un formato viejo.

Antes de retirar una capacidad válida de v1: documentar motivo, alternativa y alcance en notas públicas; anunciar deprecación en una versión menor con pruebas de ambos contratos; mantener el contrato anterior durante la serie 1.x y retirar en una mayor. Excepción justificada: una corrección de integridad/seguridad puede rechazar entradas que antes producían resultados incorrectos o inseguros, con evidencia, nota pública, mensaje claro y sin conversión silenciosa. No sustituir ese rechazo por un resultado aparentemente fiable. No hay plazo calendario/LTS ni servicio de migración obligatorio. Cambios del motor y licencias requieren revisión propia; ninguna regla de compatibilidad obliga a distribuir un componente inseguro.

## Evidencia y reproducción

`./scripts/dev.ps1 test` ejecuta el corpus con fixtures sintéticos/motor real; cinco casos adicionales de contrato (incluidos dos reportes por versión). Goldens históricos: report-0.1.0.golden.json SHA256 `93B397E53471FC2020A034F595356C6C3384CF814C0F424DBDE004071F134DE0`; report-0.2.0.golden.json `D31CF4ACD97ABC52628D49A7EFAB49A67D4F031F19663176F79D3AC24272E8C4`. Tags fuente v0.1.0/v0.2.0, finales de línea LF al congelar; comparación semántica de datos/campos existentes/límites. Perfil sintético relativo emitido por #13 y válido en v0.2.0: SHA256 `24B427262C7607BC8CF63501AA5E2679816F0DCBF10B1CFE0CA6B27A209AAE17`, sin rutas privadas ni filas. Se prueba carga histórica sin abrir/crear entradas ni reescribir evidencias, y rechazo de reejecución ante archivos ausentes. El corpus previo cubre versiones/políticas/motores desconocidos, roundtrip, cambios elegidos y privacidad.

La prueba nueva confirmó que el validador histórico SchemaComparisonService agrupaba VARCHAR según NOCASE en vez de política C. Se corrigió para coincidir con LocalSourceReader/RowDiffSession; A/a son claves distintas y un diff idéntico es vacío válido. No cambia el formato de archivos ni añade GUI/dependencias. La primera corrida también mostró un fallo de preparación/limpieza del fixture histórico con carpeta de entradas ausente; se separó la creación explícita del fixture de la carga del perfil y se aseguró limpieza incluso tras aserción fallida. No se atribuye ese fallo al archivo publicado.

Validación final local 07/12/2026: build Release sin avisos/errores, **105/105 tests**, cero omitidos, 40 s de tests. No hay controles de GUI nuevos que requieran smoke del usuario; la corrección se ejerce con el motor real y no se atribuye al ZIP v0.2.0 ya publicado.

Auditoría #17: [modelo de confianza y resultados](LOCAL_SAFETY_AUDIT.md). Solo archivos de origen confiable; READ_ONLY/allowed_paths y límites son defensas del programa, no una frontera de aislamiento del SO ni certificación frente a estructuras nativas maliciosas.
