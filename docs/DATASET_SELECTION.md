# Selección de datasets — issue #7

La ventana usa `LocalSourceReader` (#6) para CSV/Parquet/SQLite/DuckDB. Cada panel permite elegir formato explícito, pegar una ruta absoluta local o usar el selector nativo, cargar catálogo y elegir tabla. CSV/Parquet tienen una única tabla virtual `file.data`; las bases requieren elegir una tabla física. Nunca se selecciona una clave automáticamente.

CSV exige elegir delimitador, marcador NULL y confirmar el tipo de cada columna (VARCHAR también es una elección explícita). La interfaz ofrece VARCHAR, BIGINT, DOUBLE, DECIMAL(18,2), BOOLEAN, DATE, TIMESTAMP y TIMESTAMPTZ. Cambiar tipos, ruta, formato, delimitador, marcador, tabla o clave invalida el resultado anterior. Confirmar tipos describe el contrato elegido; no certifica que todos los valores sean convertibles. El escaneo posterior falla ante datos inválidos, sin omitir filas.

Solo se habilita validar cuando ambos esquemas tienen tipos confirmados y una clave elegida. Se comprueba tipo exacto de las claves y calidad con el lector: NULL/vacío o duplicados muestran conteos y bloquean la identidad. Cambios de esquema se presentan aparte por nombre; diferencias de tipos requieren revisión. La identidad válida no autoriza una futura comparación sin revalidar las fuentes. No hay botón de diff ni exportación en este issue.

Los paneles se deshabilitan durante carga/validación para impedir selecciones simultáneas. El estado se anuncia con `LiveSetting=Polite`; hay nombres accesibles, ruta editable y controles nativos de teclado. Los errores nativos no muestran SQL, valores de filas ni trazas. No se añaden dependencias, servicios ni descargas en ejecución. Se mantienen los límites read-only y offline de [lectores](LOCAL_READERS.md).

## Verificación Windows 11

Smoke mediante computer-use, 02–03/12/2026, solo fixtures sintéticos:

- Ventana legible, foco en ruta, Tab hasta Cargar y Return para cargar; controles y selección explícita de tabla/clave operables.
- DuckDB `a.duckdb`/`b.duckdb`, `main.data`/`id`: validación única/completa y columnas reordenadas emparejadas por nombre. Antes de ambas claves, validar estaba deshabilitado.
- Cambiar formato invalidó claves y resultado. CSV sin confirmar mantuvo clave y validación deshabilitadas; tras elegir BIGINT/confirmar y seleccionar id, duplicados dieron 1 grupo duplicado y comparación bloqueada.
- El primer fixture CSV mezclaba LF/CRLF y el modo estricto lo rechazó. Se corrigió el fixture a LF uniforme y se repitió la validación. No se relajó el parser.
- Parquet corrupto mostró un error legible, clave/validación deshabilitadas y permitió recuperar cargando `a.parquet` válido. Se describieron sus siete columnas, incluido STRUCT/LIST; eso es inspección de esquema, no soporte de diff anidado.
- SHA256 de `a.parquet` antes/después: `A340B00118657E2F58C386A8DCA9F0F077F677D454B4BE031CAEE948CD7F7550`. La evidencia de configuración, intentos de escritura y auxiliares sigue cubierta por los tests Core del #6, no por el hash aislado.
- Cierre correcto de la ventana de prueba. No se publican capturas del escritorio.

Reproducir con `scripts/dev.ps1 test` y `scripts/dev.ps1 run`; si PowerShell bloquea scripts, usar el comando directo de [desarrollo](DEVELOPMENT.md), sin cambiar políticas. Los fixtures del spike están en `spikes/duckdb-readonly/artifacts/runs/20261129T011242077/inputs`; si faltan, ejecutar su runner para generarlos. Para el CSV ambiguo usar UTF-8 y LF uniforme: header `id,txt`, filas `1,one` y `1,two`.

`scripts/dev.ps1 test` (03/12/2026): build Release sin avisos/errores; 43 tests correctos, 0 fallidos y 0 omitidos. Los tests de selección cubren ausencia de claves, confirmación y edición CSV, invalidación, tipos incompatibles, duplicados/NULL/vacío, conservación de bytes y errores de header. No sustituyen una auditoría completa de lector de pantalla, DPI, alto contraste o tamaño mínimo (#17). La selección SQLite usa el mismo componente y el lector probado por Core; no se afirma un nuevo smoke visual SQLite en #7. El siguiente issue es #8: conectar revisión paginada y cancelación al núcleo, respetando los formatos realmente integrados.
