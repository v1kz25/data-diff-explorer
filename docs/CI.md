# CI y corpus de regresión — issue #10

`.github/workflows/windows-ci.yml` ejecuta `scripts/ci.ps1` en PR hacia develop/main y push a esas ramas. Solo una tarea Windows x64, runner estándar `windows-2025`, timeout 20 minutos y cancelación de ejecuciones anteriores del mismo ref. No hay `pull_request_target`, secrets del proyecto, escritura del token, publicación, auto-merge o modificación de ramas. Checkout está fijado a SHA completo y no persiste credenciales.

El repositorio se verificó público. Los [runners estándar en repositorios públicos son gratuitos](https://docs.github.com/en/actions/concepts/billing-and-usage); no se usan larger runners, cachés, servicios ni uploads de artefactos/instaladores/datasets. El job tiene un guard para no ejecutarse si cambia el repositorio o pasa a privado. No se cambian límites de facturación, permisos del repositorio o configuración global. Logs y summary contienen solo información de compilación y fixtures sintéticos. No se publican datos del usuario.

`windows-2025` es Windows Server del proveedor, **no una prueba visual de Windows 11**. Los smokes Windows 11 previos siguen siendo evidencia separada. No se afirma una imagen fija: GitHub registra versión/hardware en cada run; las versiones de SDK/paquetes/extensión sí están fijadas y verificadas. No se extrapolan mediciones entre el equipo local y el runner.

## Reproducir

Desde la raíz, PowerShell:

```powershell
./scripts/ci.ps1
```

1. `dev.ps1 prepare`: única etapa con red para SDK portátil 10.0.404 (SHA512), restore con lockfiles y extensión SQLite fijada por SHA256. Todo queda dentro de `.tools`, sin instalación global.
2. `dotnet build DataDiffExplorer.slnx -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false`: nullable, avisos como errores y analizadores integrados de .NET SDK, habilitados explícitamente con AnalysisLevel 10.0. Son las reglas SDK predeterminadas aplicables, no un pentest, auditoría completa ni promesa de ausencia de vulnerabilidades.
3. `dotnet test ... --no-build --no-restore`: corpus sintético sin llamadas de red ni servicios externos en su código. Usa extensiones ya preparadas; no instala ni restaura. No se cambia firewall/Windows ni se afirma aislamiento de red del SO. Los fallos y tests omitidos hacen fallar el script.
4. `dev.ps1 publish`: self-contained win-x64 sin restore; comprueba presencia de ejecutable, DLL, runtime coreclr y extensión SQLite. Verifica salida local, no instala ni ejecuta GUI en el runner, no crea releases.

Resultados locales en `.tools/ci-results/regression.trx` y `summary.md`. En Actions se muestran conteos y perfil numérico en Job Summary; no se suben TRX, datasets o binarios. Los tests crean/limpian sus propios fixtures y espacios de trabajo. Golden JSON está versionado y es sintético. No se necesita un archivo privado ni ejecutar todo el PoC antiguo. Si PowerShell bloquea scripts, no cambiar políticas: usar un host de desarrollo autorizado o los comandos explícitos de [desarrollo](DEVELOPMENT.md).

## Corpus ejecutado

| Área | Referencia | Regresiones principales |
| --- | --- | --- |
| Catálogo y esquema | LocalDatabaseTests, SchemaKeyTests | Entradas inválidas/ausentes, tablas físicas, nombres adversariales, tipos/nulabilidad/orden, claves explícitas NULL/vacío/duplicadas |
| Cuatro lectores | SourceReaderTests | CSV estricto/headers/NULL quoted, Parquet anidado solo metadatos, afinidad SQLite, extensión ausente/hash incorrecto/WAL, archivos bloqueados/corruptos, atributos ReadOnly, hashes/inventarios/handles |
| Diff Core | RowDiffTests | Referencia manual de altas/bajas/cambios, paginación completa pequeña, binario/NaN/decimales/timestamps, fuentes distintas, snapshot estable, esquema obsoleto y cancelación real de un millón |
| Selección/revisión | SelectionFlowTests, DiffReviewTests | Tipos CSV confirmados, invalidación, identidades ambiguas, desconocido frente a vacío, páginas/reintento/cancelación y perfil medido de un millón |
| Informe | ReportExportTests y Fixtures/report-v1.golden.json | JSON/Unicode/control, bytes entre culturas, números/fechas exactos, no sobrescritura de originales, carrera de destino, cancelación, límite real de 256 MiB y de 100.000 filas |
| Negativas de escritura | ReadOnlySafetyTests | Abre la **conexión interna real del lector**, confirma readonly en catálogo y exige errores read-only en CREATE/INSERT/UPDATE/DELETE; COPY externo se rechaza; hash/inventario iguales y handle liberado |

`InternalsVisibleTo` se limita al assembly de tests para comprobar esa conexión sin exponerla como API pública de la aplicación. No se usa SQL ni rutas suministradas por el usuario. Las negativas nuevas ejercitan DuckDB; los otros formatos conservan sus pruebas de configuración/read-only/hash y límites, sin afirmar nuevas pruebas de escritura arbitraria SQLite.

El perfil `MillionRowViewModelKeepsFiftyRowsWithMeasuredProcessMemory` registra tiempo, residentes/privados/gestionados muestreados cada 20 ms, tamaño y entorno. Umbrales de 128 MiB gestionados/768 MiB residentes pertenecen a ese fixture, sin límite temporal fijo para evitar suponer máquinas equivalentes. No incluye renderizado, puede perder picos y el proceso testhost contiene generación y otras pruebas. Las mediciones históricas están en [DIFF_REVIEW.md](DIFF_REVIEW.md), no se sustituyen por estimaciones del CI.

## Verificación y límites

04/12/2026, ejecución local real `scripts/ci.ps1` en Windows 11: restore bloqueado, compilación/análisis sin avisos/errores, **58/58 tests correctos, 0 omitidos**, TRX/resumen generados y publicación verificada. Perfil de esa ejecución: creación/primera página 1505,581 ms; veinte páginas 78,426 ms; residente 316.973.056, privado 279.273.472 y gestionado 7.648.968 bytes muestreados; retiene 50 filas. No es una medición de GUI ni una promesa de rendimiento.

La ejecución hospedada se consulta en Checks de la PR del #10 y en Actions; su URL/resultado real se registran en la PR una vez completada. No se considera aprobada por existir este YAML. El pipeline no cambia protección de ramas ni hace obligatorio el check automáticamente: esa configuración es una decisión del propietario. No hace falta prueba manual de GUI para cambios de CI. Siguiente issue: #11, preparar candidato experimental y checklist; tags/releases siguen requiriendo aprobación explícita.
