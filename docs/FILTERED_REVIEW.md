# Filtros y navegación — issue #14

La revisión DuckDB permite filtrar el snapshot completo por categoría, columna modificada y búsqueda literal limitada a una columna VARCHAR explícita. Los filtros se combinan con AND y se aplican mediante botón o Enter en el buscador. No vuelven a abrir las entradas ni recalculan el diff. Sin dependencias nuevas, servicios ni coste obligatorio.

## Semántica y límites

- Categorías: todas, añadidas, eliminadas o modificadas. El total global permanece visible; el resumen filtrado cuenta exactamente cada categoría sobre todo el snapshot, no solo la página visible.
- Columna modificada: solo columnas no clave; exige categoría Modified y `IS DISTINCT FROM` nativo entre antes/después. Por tanto, combinarla con Añadidas/Eliminadas da cero coincidencias. Respeta NULL, NaN, ±0, DECIMAL, BLOB y UTC del contrato existente. Las columnas físicas reordenadas se emparejan por nombre.
- Búsqueda: subcadena literal exacta, distingue mayúsculas y no normaliza Unicode. Una columna VARCHAR por consulta, incluidos keys VARCHAR con nombres distintos por lado. Coincide si antes o después contiene el texto, contando la fila una sola vez. No interpreta SQL, regex, comodines `%`/`_`, números, fechas, NULL ni BLOB. Vacío significa sin búsqueda; máximo 256 unidades UTF-16, exceso rechazado sin truncar. El texto y categoría se parametrizan; los alias de columna son internos y validados contra el esquema del snapshot.
- Cambiar controles deja un aviso de filtros pendientes y conserva la vista aplicada. Aplicar publica juntos resumen/primera página solo al completar. Cancelar o rechazar conserva filtro, conteos y página anteriores. Cero coincidencias no equivale a cero diferencias globales ni a formato desconocido.
- Quitar filtros restaura el resultado global. Fuentes nuevas/clave distinta invalidan resultado y filtros. Los perfiles #13 siguen guardando configuración de comparación; no persisten estos controles.
- **Exportar JSON completo** conserva el contrato #9: exporta todo el snapshot, independientemente del filtro, con sus límites y sin sobrescribir. No hay exportación parcial implícita.

## Paginación y recursos

Orden fijo por posición única del snapshot, creada según la clave explícita binaria. No se ofrece orden arbitrario. Cada cursor incluye sesión, posición y filtro exacto; se rechazan cursores de otra sesión/filtro. Consultas de página usan `position > $after ORDER BY position` y las anteriores `position < $before ORDER BY position DESC`, con el mismo predicado; se invierte únicamente la página obtenida. No se calcula Anterior restando 50 a posiciones que pueden tener huecos.

Se leen tamaño+1 filas para saber si hay otra página, como máximo 101 en Core, y se devuelve hasta 100. La UI retiene hasta 50 filas y su detalle, resumen y cursores; sin cargar el resultado completo, conservar páginas anteriores ni crecer un historial de cursores. Los rótulos indican posiciones del snapshot, no ordinales consecutivos de coincidencias. Aplicar el filtro recorre el snapshot para contar; páginas/resumen se cancelan y serializan con el gate existente. El snapshot continúa local en DuckDB, con su límite de motor 256 MB y temporales 1 GB; estos límites no son límites de memoria total del proceso.

## Pruebas y reproducción

`./scripts/dev.ps1 test`: 100 tests, incluidos seis nuevos casos con motor real. Cubren combinaciones, búsqueda antes/después literal/binaria, NULL/NaN/±0/BLOB/DECIMAL/UTC, identificadores adversariales, tipos no buscables, exceso de texto, cursores ajenos/incompatibles, cancelación, vuelta sin huecos/repeticiones, cero coincidencias, invalidación y exportación completa desde una vista filtrada. Fixtures sintéticos; hashes intactos.

Medición aislada reproducible después de compilar (herramientas preparadas, sin red):

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.tools/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $PWD '.tools/packages'
./.tools/dotnet/dotnet.exe test tests/DataDiffExplorer.Tests/DataDiffExplorer.Tests.csproj -c Release --no-build --no-restore --filter FullyQualifiedName~MillionRowFilteredSnapshot --results-directory .tools/issue14-results --logger 'trx;LogFileName=filters.trx'
```

[Medición del 06/12/2026](evidence/filtered-review-1m.json): dos tablas de 1.000.000 filas en un DuckDB de 1.060.864 bytes (datos repetitivos comprimibles), 1.000.000 modificaciones. Filtro Modified + cambio de n + txt contiene needle: 335 coincidencias de referencia, siete páginas de hasta 50. Windows 11 build 26300, Ryzen 5 3600, 12 procesadores lógicos, memoria disponible al runtime 25.676.767.232 bytes; .NET 10.0.15.

| Medición | Resultado |
| --- | ---: |
| Resumen filtrado completo | 17,3832 ms |
| Siete páginas | 23,5907 / 14,0779 / 12,5184 / 9,6707 / 7,3397 / 5,7558 / 3,2627 ms |
| Residente inicial / máximo muestreado | 90.157.056 / 90.677.248 bytes |
| Privada / gestionada máximas muestreadas | 47.075.328 / 7.964.024 bytes |
| Filas retenidas por página | hasta 50 |

Stopwatch excluye generación/materialización/hash del fixture; snapshot caliente, una ejecución, sin distribución estadística ni caché fría. Muestreo cada 20 ms del proceso testhost completo; puede perder picos e incluye generación/otras pruebas previas. Gestionada no incluye motor nativo, privada y residente miden conceptos distintos. Avalonia/renderizado no incluidos; no extrapolar a otros datos, tamaños o equipos. El test recorre todas las coincidencias y compara claves con la referencia matemática, comprueba regreso a la página anterior y hashes.

Smoke visual Windows 11 de desarrollo con los dos archivos sintéticos de un millón de filas del benchmark #4: categoría Modificadas y columna txt seleccionadas con End/Enter, Tab al buscador, escribir 99 y Enter aplica. 45.739 coincidencias; primera página posiciones 99–2992, siguiente 2993–5499, flecha abajo muestra detalle id=2994 y Tab/Espacio en Anterior restaura 99–2992. Columna modificada n (sin cambios en ese fixture) produce cero coincidencias conservando el global; Quitar filtros restaura 1/1/999999. Cierre 0, dos hashes intactos y ningún auxiliar en entradas. [Resumen sin rutas privadas](evidence/filtered-review-smoke.json). El aviso de categoría aplicada se tradujo al español después del smoke; sin cambio de lógica. No es smoke de ZIP/VM ni auditoría completa DPI/lector de pantalla; distribución en #15, accesibilidad ampliada en #17.

Para repetir GUI: `./scripts/dev.ps1 run`, abrir fixtures sintéticos de `tools/RowDiffBenchmark/artifacts` (generables con RowDiffBenchmark, ver ROW_DIFF.md), validar main.data/id, comparar y seguir la secuencia anterior. No requiere abrir archivos privados. La CI conserva preparación separada y publica localmente para verificar nativas, sin subir datos/artefactos.
