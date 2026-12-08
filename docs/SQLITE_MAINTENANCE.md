# Revisión de mantenimiento SQLite — issue #44

Revisión documental/técnica del 08/12/2026. No cambia binarios, dependencias, hashes ni archivos publicados de v1.0.0.

## Evidencia fijada

- DuckDB.NET 1.5.6.1 / motor 1.5.6. Extensión Windows x64 sqlite_scanner de revisión 5274128259f73166c1f37f01190a4601f84c5525.
- El SHA256 esperado en SqliteExtension.cs es 8EA084754E9BA052E072B351E64A52B8DFC9498D1E0A18EF421C2C793C5AF2A1. La aplicación rechaza otro hash y no instala/actualiza extensiones en runtime.
- La [cabecera fijada](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite/sqlite3.h) declara SQLite 3.38.1 / source ID de 12/03/2022. Esto es evidencia de código fuente, no una consulta de versión al binario ni una auditoría de todos los parches del proveedor.
- [Apertura nativa](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite_db.cpp): READ_ONLY se traduce a SQLITE_OPEN_READONLY. LocalSourceReader usa ATTACH READ_ONLY y conserva el aislamiento/configuración documentado en LOCAL_SAFETY_AUDIT.

## Qué significa el riesgo

El [historial oficial de SQLite](https://sqlite.org/changes.html) incluye numerosas correcciones posteriores; 3.55.0 fue publicada el 07/12/2026. La antigüedad justifica mantenimiento, pero no demuestra por sí sola una vulnerabilidad explotable en el flujo admitido. No se ha ejecutado un exploit ni certificado ausencia de vulnerabilidades.

La [guía oficial de SQLite](https://sqlite.org/security.html) distingue SQL y archivos no confiables y recomienda defensas por conexión. READ_ONLY evita escrituras solicitadas; no es una frontera de aislamiento de un parser nativo. No están certificados en esta integración trusted_schema/DEFENSIVE ni límites de heap internos de SQLite. Los límites de DuckDB no sustituyen esas APIs.

La revisión actual upstream [c22d3938](https://github.com/duckdb/sqlite_scanner/commit/c22d3938a5dc4c22c44310b699143aa6960be67c) actualiza el submódulo DuckDB a v2.0.1. No es evidencia de un reemplazo compatible con la ABI 1.5.6 ni de qué SQLite incluiría un paquete Windows concreto.

## Decisión y siguiente mantenimiento acotado

Mantener los bytes publicados de v1.0.0 y el alcance de archivos confiables mientras se prepara un candidato verificado. No intercambiar DLL/extensión por otra ni desactivar verificación de firmas/hash.

La siguiente tarea concreta es identificar una combinación oficial motor/provider/extensión compatible y mantenida, fijar revisión/source ID y comprobar la versión SQLite del artefacto cuando la superficie lo permita. Si no existe reemplazo soportado, valorar retirar temporalmente SQLite de un próximo candidato o aislar su lectura; esa decisión requiere revisión del propietario. No se anuncia una corrección aplicada con esta documentación.

Antes de cambiar la combinación: revisar avisos oficiales y aplicabilidad, licencias/NOTICE, lockfiles, hashes de archives/nativas y límites; repetir corpus de lectores/afinidad/entradas dañadas, read-only y archivos intactos, cierre/cancelación y smoke del ZIP exacto offline en Windows x64. Publicar cualquier corrección mediante una nueva versión autorizada, sin sustituir assets de v1.0.0.

## Alcance público

Diff de filas únicamente DuckDB plano compatible. CSV/Parquet/SQLite: catálogo, esquema, muestras y claves. La descripción de GitHub se ajustó a ese alcance; el proyecto no pasa a ofrecer diff de filas de esos otros formatos.

Esta revisión no reejecuta la VM ni atribuye nuevas pruebas a la release. Se inspeccionaron fuente/manifiestos/código de carga y fuentes oficiales. La actualización nativa permanece como mantenimiento pendiente, sin un backlog adicional de funcionalidades.
