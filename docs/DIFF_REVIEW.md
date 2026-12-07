# Revisión paginada — issue #8

Tras cargar y validar claves de dos tablas DuckDB, **Comparar filas DuckDB** abre la pestaña Diferencias. El núcleo vuelve a validar esquema y claves: la validación previa no es una autorización permanente. Los paneles de fuentes quedan deshabilitados durante la operación, que se ejecuta fuera del hilo UI. Se informa la etapa real con una barra indeterminada, sin porcentajes estimados.

Se muestran conteos exactos de añadidas/eliminadas/modificadas y como máximo 50 diferencias por página. Anterior/Siguiente usan el ordinal estable del snapshot del #4; no hay lista creciente ni historial de páginas en memoria. Una tabla de cuatro columnas muestra categoría, clave y vista previa antes/después. La lista virtualiza sus elementos visibles; seleccionar una fila permite leer/copiar el detalle completo de esa fila. Las vistas previas son abreviadas (240 caracteres y altura acotada), nunca la evidencia del resultado: el detalle conserva el contenido admitido por el núcleo. NULL, `""` y fila ausente se distinguen, y controles/comillas/barras se escapan para evitar confundir contenido con formato. Fechas .NET usan formato O y números cultura invariante.

Desconocidas **sin evaluar** significa que no hay resultado fiable; no equivale a cero diferencias. Tipos no admitidos, columnas incompatibles, fuentes que cambiaron y claves ambiguas producen rechazo explícito, sin filas inventadas ni éxito parcial. Solo cuando el contrato plano se valida completamente se informa desconocidas=0. Una comparación vacía correcta muestra conteos cero y «Sin diferencias».

**Límite deliberado:** CSV/Parquet/SQLite se pueden seleccionar e inspeccionar mediante #7, pero su botón de diff permanece deshabilitado. #8 conecta el núcleo ya probado, sin crear adaptadores nuevos ni afirmar comparación anidada. Se mantienen los límites del [contrato Core](ROW_DIFF.md): una clave explícita, hasta 32 columnas planas por lado, celdas de texto hasta 4096 caracteres, igualdad binaria exacta y sin conversiones/tolerancias. La UI presenta la política NaN=NaN y TIMESTAMPTZ por instante UTC. No hay filtros, exportación ni persistencia del resultado tras cerrar.

Cancelar creación interrumpe DuckDB y elimina el espacio propio sin publicar páginas parciales. Cancelar una página conserva la página anterior y permite reintentar. Cambiar una fuente/clave o revalidar descarta la página y encola la limpieza del snapshot; cerrar cancela, espera la operación y libera el resultado. La limpieza nativa se ejecuta fuera del hilo UI. No se escriben entradas, ni se añaden descargas, servicios o dependencias.

## Pruebas y mediciones (03/12/2026)

Build Release sin avisos/errores y 49 tests correctos, 0 fallidos/omitidos; publicación local self-contained win-x64 correcta. Tests de viewmodel con el motor real: navegación 1–50/51–100/101–125 y regreso sin huecos, detalle y cancelación de página con reintento; ausencia de diferencias frente a formato no evaluable; invalidación desde la selección principal; cancelación durante materialización de 1 millón de filas, ausencia de filas parciales, hashes/handles/temporales conservados. Se mantienen las pruebas negativas de escritura/configuración READ_ONLY del spike y las del núcleo; un hash aislado no demuestra ausencia de intentos de escritura.

Medición reproducible de viewmodel (no renderizado), [evidencia numérica](evidence/diff-review-1m.json): dos tablas de 1.000.000 filas en un DuckDB sintético de 9.711.616 bytes, 1.000.000 modificaciones, páginas de 50. Windows 11 build 26300 x64, Ryzen 5 3600/12 hilos lógicos, memoria disponible al runtime 25.676.767.232 bytes, .NET 10.0.15.

| Medición | Resultado |
| --- | ---: |
| Crear resultado y primera página | 1.908,787 ms |
| Presentar veinte páginas de 50, incluido detalle y previews | 81,537 ms |
| Residente inicial / pico muestreado | 75.165.696 / 306.360.320 bytes |
| Pico privado muestreado | 267.956.224 bytes |
| Pico gestionado .NET muestreado | 7.636.000 bytes |
| Filas retenidas | 50 |

Stopwatch excluye generación/hashing; proceso testhost incluye generación del fixture y puede incluir otras pruebas. Muestreo cada 20 ms, puede perder picos. Gestionada no incluye DuckDB nativo. Se comprueban umbrales de 128 MiB gestionados y 768 MiB residentes para este fixture. No es una promesa universal, prueba de caché fría ni medición estadística. No se extrapola a otros tamaños/equipos. La memoria del renderizado de Avalonia no está incluida en esa medición.

Reproducir con `scripts/dev.ps1 test`. Para guardar el JSON que escribe el test en TestContext, después de compilar:

```powershell
.\.tools\dotnet\dotnet.exe test tests/DataDiffExplorer.Tests/DataDiffExplorer.Tests.csproj -c Release --no-build --no-restore --filter FullyQualifiedName~MillionRowViewModel --logger 'trx;LogFileName=issue-8-memory.trx'
```

Smoke Windows 11 mediante computer-use: dos archivos sintéticos de 1 millón de filas del benchmark #4 (6.565.888 bytes cada uno), selección explícita `main.data/id`, cambio automático de pestaña, etapa y botón cancelar visibles sin bloqueo, conteos 1 alta/1 baja/999.999 modificaciones. Página 1–50 → 51–100 → 1–50, detalle de id=2 y selección por flecha abajo a id=3 comprobados. Vaciar una ruta descartó filas/conteos y deshabilitó comparar. El clic de cancelación llegó tras finalizar y se observó el botón deshabilitado: no se afirma cancelación visual efectiva durante ese smoke; la interrupción durante creación y página se ejecutó en tests reales del viewmodel. Cierre correcto, sin directorios `data-diff-session-*` nuevos; inventario de entradas solo con los dos originales y hashes idénticos:

- a.duckdb: `27E424F11DC8C586F6DECBC2D68E73F01AB86E591BA43A9064091021500201A6`
- b.duckdb: `D8D00500AF9C0C37C7D412D7A649073C7ACADCD4603511FA673C79A8700BF8B4`

Para repetir el smoke, generar entradas con el benchmark de [ROW_DIFF.md](ROW_DIFF.md), abrir ambos archivos y elegir `main.data/id`. No se publican capturas del escritorio. DPI/lector de pantalla completos y distribución en otra máquina siguen pendientes; no queda una prueba manual del usuario necesaria para este alcance. Siguiente issue: #9, exportar un reporte local reproducible desde el snapshot validado.

Actualización #12: el [contrato actual de valores especiales](SPECIAL_VALUES.md) admite BLOB acotado mostrado como Base64, presenta offset UTC y explicita NaN/±0. Rechaza precisión/rango no representables sin resultado parcial. No añade controles ni filtros; las mediciones y smoke anteriores conservan su alcance histórico.

Actualización #14: [filtros y navegación actuales](FILTERED_REVIEW.md) añaden categoría/columna, búsqueda literal VARCHAR y resúmenes sobre el snapshot completo. Anterior usa keyset inverso, sin historial creciente ni aritmética de posiciones. Exportar JSON completo conserva el contrato #9. Los límites y mediciones del #8 anteriores son históricos.
