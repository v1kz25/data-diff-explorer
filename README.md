# data-diff-explorer

> Estado: spike #1, base #2 y validación de esquemas/claves #3 comprobados. El #4 añade un núcleo de diff paginado DuckDB; **todavía no está conectado a la ventana**.

Aplicación de escritorio read-only para comparar datasets CSV/Parquet y tablas SQLite/DuckDB.

## Objetivo

Identificar cambios de esquema, registros y calidad entre dos conjuntos de datos locales sin alterar los originales.

## Stack evaluado

C#/.NET 10 + Avalonia 12.2.0 + DuckDB.NET 1.5.6.1. El [spike #1](docs/DUCKDB_SPIKE.md) recomienda continuar con un contrato plano y claves válidas; documenta pruebas read-only, licencias, requisitos offline y límites. El issue #2 añade una ventana y publicación local iniciales.

La ventana permite seleccionar explícitamente CSV/Parquet/SQLite/DuckDB locales, elegir tabla y columna clave por lado, ver tipos y diferencias de esquema y advertir claves ambiguas. CSV exige confirmar sus tipos antes de elegir clave; no hay inferencia automática. El catálogo está limitado a 100 tablas físicas por archivo. No compara filas, no edita datos y no abre automáticamente archivos del usuario. Pruebas y comandos: [desarrollo](docs/DEVELOPMENT.md).

El [núcleo de diff #4](docs/ROW_DIFF.md) clasifica altas/bajas/modificaciones y conserva un resultado local para devolver páginas repetibles, con cancelación y entradas read-only. Solo tablas DuckDB planas están integradas en ese núcleo por ahora; los demás formatos del spike requieren los lectores del #6.

El [#6](docs/LOCAL_READERS.md) incorpora lectores Core para CSV/Parquet/SQLite/DuckDB, con catálogo, esquema, muestras acotadas y validación de clave. El [#7](docs/DATASET_SELECTION.md) los integra en la selección de la ventana; el diff sigue limitado a DuckDB hasta integrar la revisión del #8.

## MVP previsto

- abrir localmente CSV/Parquet y tablas SQLite/DuckDB
- seleccionar claves y comparar esquemas
- detectar filas añadidas, eliminadas o modificadas
- navegar diferencias paginadas y exportar un reporte

### Fuera del MVP

- edición de datos
- cliente SQL general
- conexiones remotas y servidores
- LLM/servicios de pago
- cargar datasets completos en memoria

## Desarrollo

- Ver [roadmap](docs/ROADMAP.md), [guía de desarrollo](docs/DEVELOPMENT.md) y [AGENTS.md](AGENTS.md).
- El punto de entrada son los GitHub Issues, no implementar el MVP de golpe.
- Desarrollo principalmente desde Windows 11; sin infraestructura de pago. Preparación: `./scripts/dev.ps1 prepare`; tests: `./scripts/dev.ps1 test`; ventana: `./scripts/dev.ps1 run`.

## Riesgos

Escalabilidad, colisiones en keys, semántica NULL/NaN/timestamp, tipos anidados de Parquet, distribución de UI Avalonia.

## Referencias

- https://duckdb.org/
- https://github.com/l1xnan/duckling
- https://github.com/antonycourtney/tad

## Licencia

**Pendiente de decisión.** Este repositorio se publica sin archivo LICENSE por ahora. Ser público en GitHub no otorga automáticamente permiso para copiar, modificar o redistribuir su contenido.
