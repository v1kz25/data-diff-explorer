# data-diff-explorer

> **v1.0.0 · Windows 11 x64 portable.** [Descargar versión estable](https://github.com/v1kz25/data-diff-explorer/releases/tag/v1.0.0) · [Instalación y uso](docs/WINDOWS_DISTRIBUTION.md) · [Pruebas y límites](docs/STABLE_RELEASE.md). Diff de filas para **DuckDB plano compatible**; CSV/Parquet/SQLite permiten revisar esquema, muestras y clave.

Aplicación de escritorio read-only para comparar datasets CSV/Parquet y tablas SQLite/DuckDB.

## Objetivo

Identificar cambios de esquema, registros y calidad entre dos conjuntos de datos locales sin alterar los originales.

## Stack evaluado

C#/.NET 10 + Avalonia 12.2.0 + DuckDB.NET 1.5.6.1. El [spike #1](docs/DUCKDB_SPIKE.md) recomienda continuar con un contrato plano y claves válidas; documenta pruebas read-only, licencias, requisitos offline y límites. El issue #2 añade una ventana y publicación local iniciales.

La ventana permite seleccionar explícitamente CSV/Parquet/SQLite/DuckDB locales, elegir tabla y columna clave por lado, ver tipos y diferencias de esquema y advertir claves ambiguas. CSV exige confirmar sus tipos antes de elegir clave; no hay inferencia automática. El catálogo está limitado a 100 tablas físicas por archivo. No edita datos ni abre automáticamente archivos del usuario. Pruebas y comandos: [desarrollo](docs/DEVELOPMENT.md).

El [núcleo de diff #4](docs/ROW_DIFF.md) clasifica altas/bajas/modificaciones y conserva un resultado local para devolver páginas repetibles, con cancelación y entradas read-only. La [revisión visual #8](docs/DIFF_REVIEW.md) muestra hasta 50 diferencias, detalle y navegación anterior/siguiente. Solo tablas DuckDB planas están integradas en el diff por ahora; se rechazan tipos/columnas incompatibles y claves ambiguas.

El [informe local #9](docs/LOCAL_REPORT.md) exporta el snapshot validado a JSON, con resumen, esquema, evidencia de claves y valores antes/después. Admite hasta 100.000 diferencias y 256 MiB, sin sobrescribir ni truncar; no exporta rutas de entrada ni SQL.

El [#6](docs/LOCAL_READERS.md) incorpora lectores Core para CSV/Parquet/SQLite/DuckDB, con catálogo, esquema, muestras acotadas y validación de clave. El [#7](docs/DATASET_SELECTION.md) los integra en la selección de la ventana. Su lectura no implica soporte de diff de filas para CSV/Parquet/SQLite; esa integración sigue pendiente.

Desarrollo posterior a v0.1.0: el [#12](docs/SPECIAL_VALUES.md) añade BLOB acotado (4096 bytes) y UTC explícito, limita DECIMAL a 28 dígitos y rechaza valores temporales no representables. Su matriz conserva los límites de los formatos; se incluyen en v0.2.0; el ZIP v0.1.0 publicado conserva sus bytes originales.

El [#13](docs/PROFILES.md) añade perfiles JSON locales de comparación DuckDB: rutas relativas/absolutas, esquema/claves y SHA256, sin filas. Cargar no abre datasets; reejecutar exige validación nueva y elección explícita ante contenido cambiado. Incluido en v0.2.0.

El [#14](docs/FILTERED_REVIEW.md) añade filtros por categoría/columna, búsqueda literal VARCHAR y resúmenes filtrados sobre el snapshot completo. Navegación estable en ambas direcciones; exportación JSON completa explícita. Incluido en v0.2.0.

El [candidato v0.2.0 #15](docs/SECOND_PRERELEASE.md) conserva el alcance de formatos, añade perfiles/filtros y aporta comparación de rendimiento con v0.1.0, matriz de lectores y smoke del ZIP exacto en Windows 11. [Distribución experimental v0.2.0 y descargas](https://github.com/v1kz25/data-diff-explorer/releases/tag/v0.2.0).

El [contrato público #16](docs/CONTRACTS.md) fija semántica, límites, errores y compatibilidad de informes/perfiles hacia v1.0.0, con goldens conservados de v0.1/v0.2. Auditoría/distribución completadas; véase el [checklist estable #19](docs/STABLE_RELEASE.md).

La [auditoría local #17](docs/LOCAL_SAFETY_AUDIT.md) añade configuración bloqueada, validación de rutas y mejoras accesibles. Abre únicamente archivos de origen confiable: read-only no aísla un archivo nativo malicioso. Consulta riesgos residuales y evidencia antes de compartir perfiles/informes.

La [distribución portable #18](docs/DISTRIBUTION_VALIDATION.md) verifica el candidato exacto 1.0.0 offline en VM Windows 11 sin runtime adicional, con cierre 0 e inventarios intactos. [Guía de instalación y mantenimiento](docs/WINDOWS_DISTRIBUTION.md). El [checklist estable #19](docs/STABLE_RELEASE.md) registra el alcance, los riesgos y la publicación autorizada.

## Alcance de v1.0.0

- abrir localmente CSV/Parquet y tablas SQLite/DuckDB
- seleccionar claves y comparar esquemas
- detectar filas añadidas, eliminadas o modificadas en DuckDB plano compatible
- navegar diferencias paginadas y exportar un reporte

### Fuera del alcance

- edición de datos
- cliente SQL general
- conexiones remotas y servidores
- LLM/servicios de pago
- cargar datasets completos en memoria

## Desarrollo

- Ver [roadmap](docs/ROADMAP.md), [guía de desarrollo](docs/DEVELOPMENT.md) y [AGENTS.md](AGENTS.md).
- El punto de entrada son los GitHub Issues, no implementar el MVP de golpe.
- Desarrollo principalmente desde Windows 11; sin infraestructura de pago. Preparación: `./scripts/dev.ps1 prepare`; tests: `./scripts/dev.ps1 test`; ventana: `./scripts/dev.ps1 run`.
- [CI y corpus de regresión](docs/CI.md): `./scripts/ci.ps1` prepara herramientas, analiza, ejecuta tests sintéticos y comprueba la publicación local. GitHub usa únicamente runner Windows estándar del repositorio público, sin subir artefactos.
- [Distribución experimental v0.1.0](docs/EXPERIMENTAL_CANDIDATE.md): ZIP autocontenido Windows x64 verificado en VM sin runtime adicional. [Descargas y notas](https://github.com/v1kz25/data-diff-explorer/releases/tag/v0.1.0). Diff de filas exclusivamente DuckDB plano; los demás formatos permiten revisar esquema y clave.

## Riesgos

Escalabilidad, colisiones en keys, semántica NULL/NaN/timestamp, tipos anidados de Parquet, distribución de UI Avalonia.

## Referencias

- https://duckdb.org/
- https://github.com/l1xnan/duckling
- https://github.com/antonycourtney/tad

## Licencia

El código del proyecto se distribuye bajo [MIT](LICENSE), con Copyright (c) 2026 Pablo Viqueira, por decisión expresa del propietario el 06/12/2026. Las dependencias conservan sus propias licencias y avisos; ver [dependencias](docs/DEPENDENCIES.md). La licencia del código no sustituye la revisión del paquete binario ni aprueba una release.
