# Segunda prerelease v0.2.0 — issue #15

Alcance comprobado: lectores de esquema/muestra/clave CSV, Parquet, SQLite y DuckDB; diff de filas únicamente DuckDB plano. La versión añade [valores especiales](SPECIAL_VALUES.md), [perfiles locales](PROFILES.md) y [filtros/navegación](FILTERED_REVIEW.md). Sin dependencias nuevas, servicios ni coste obligatorio. No hay diff de filas CSV/Parquet/SQLite, anidados, claves compuestas, instalador firmado ni recuperación de sesiones.

## Rendimiento comparado

Windows 11 x64 build 26300, Ryzen 5 3600, 12 procesadores lógicos, RAM disponible al runtime 25.676.767.232 bytes; SDK 10.0.404/runtime 10.0.15. Baseline: código del tag v0.1.0 (`93b2cca09d26ae3566c21f1977f60e1d7a64f1f2`), archivado en una carpeta nueva de .tools y compilado con el mismo SDK/caché. Actual: Core integrado hasta #14 (`27a690b`); el modo numérico del harness es el mismo, con un dispatch nuevo de lectores que no se ejecuta en esta comparación. No se recompiló ni alteró el ZIP v0.1.0 publicado.

`./scripts/benchmark-versions.ps1` restaura el baseline exclusivamente desde paquetes preparados y un feed local vacío; no descarga ni instala herramientas. Ejecuta dos tamaños, tres procesos/repeticiones por versión y tamaño, alternando el orden entre versiones. Los generadores producen los mismos datos sintéticos, dos archivos por corrida, y verifican conteos, paginación, hashes/inventario, eventos de escritura y limpieza del workspace. No se modifica la rama ni el tag del baseline. [Doce mediciones completas](evidence/version-benchmarks-0.2.json).

| Filas por lado | Versión | Mediana creación | Mediana diez páginas de 100 + última de 50 | Residente máximo muestreado entre repeticiones |
| --- | --- | ---: | ---: | ---: |
| 10.000 | v0.1.0 | 79,3036 ms | 25,9805 ms | 54.722.560–55.730.176 bytes |
| 10.000 | actual | 69,3590 ms | 32,2730 ms | 54.976.512–55.955.456 bytes |
| 1.000.000 | v0.1.0 | 1.565,2878 ms | 88,7441 ms | 310.407.168–318.033.920 bytes |
| 1.000.000 | actual | 1.611,6011 ms | 91,2980 ms | 313.917.440–317.509.632 bytes |

Un millón: diferencia descriptiva de mediana de creación aproximadamente +3%; tres repeticiones y caché del SO no controlada no permiten atribuir causalidad o significancia. No se observa un cuello que justifique cambiar el algoritmo en este issue; se conserva. Tiempo excluye generación/hashing; memoria del proceso incluye preparación, nativas y runtime. Muestreo 20 ms puede perder picos; las cifras privadas/gestionadas y tamaño de entradas están en cada registro. No incluye Avalonia, caché fría ni otros equipos/datasets. El límite de 256 MB de DuckDB no limita el proceso completo. El resultado actual solicita una fila adicional por página para lookahead; no carga el dataset en estructuras de UI.

## Matriz de lectores

Modo nuevo reproducible del harness, después de preparar las herramientas:

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.tools/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $PWD '.tools/packages'
./.tools/dotnet/dotnet.exe build tools/RowDiffBenchmark/RowDiffBenchmark.csproj -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false
$extension = (Resolve-Path .tools/reader-extensions/v1.5.6/windows_amd64/sqlite_scanner.duckdb_extension).Path
./.tools/dotnet/dotnet.exe tools/RowDiffBenchmark/bin/Release/net10.0/RowDiffBenchmark.dll readers 10000 $extension
./.tools/dotnet/dotnet.exe tools/RowDiffBenchmark/bin/Release/net10.0/RowDiffBenchmark.dll readers 1000000 $extension
```

Cada corrida prepara ocho archivos sintéticos nuevos (dos por formato; id BIGINT, txt VARCHAR, n DOUBLE) y luego mide exclusivamente lectura con entradas de atributo read-only. CSV usa tipos explícitos, SQLite el scanner ya preparado con hash verificado, DuckDB/SQLite ATTACH READ_ONLY y los otros lectores restringidos al archivo elegido. Esquema de 3 columnas, muestra de 25 filas por archivo, clave id completa/única con conteo exacto y hashes/inventario intactos. [Resultados completos](evidence/reader-benchmarks-0.2.json).

Tiempos siguientes suman las dos operaciones (una por archivo), no son medias por archivo:

| Formato | Filas por archivo | Bytes de ambos archivos | Catálogo / esquema / muestra / clave, ms | Residente máximo muestreado, bytes |
| --- | ---: | ---: | --- | ---: |
| DuckDB | 10.000 | 1.073.152 | 74,74 / 66,61 / 76,27 / 75,72 | 54.063.104 |
| SQLite | 10.000 | 507.904 | 221,13 / 220,65 / 230,48 / 242,29 | 59.658.240 |
| CSV | 10.000 | 353.378 | 64,02 / 54,92 / 71,05 / 79,15 | 61.100.032 |
| Parquet | 10.000 | 249.452 | 52,25 / 58,89 / 63,97 / 75,86 | 61.792.256 |
| DuckDB | 1.000.000 | 13.131.776 | 81,55 / 73,57 / 81,20 / 226,95 | 105.865.216 |
| SQLite | 1.000.000 | 57.081.856 | 220,89 / 216,72 / 234,54 / 714,25 | 119.701.504 |
| CSV | 1.000.000 | 47.333.378 | 55,46 / 55,36 / 77,94 / 469,60 | 158.380.032 |
| Parquet | 1.000.000 | 24.819.814 | 52,33 / 50,57 / 63,99 / 226,16 | 112.029.696 |

Una corrida/proceso por tamaño, formatos secuenciales; memoria incluye preparación/formatos previos. Cache del SO no controlada, muestreo 20 ms, sin renderizado ni extrapolación. No se comparan estos tiempos con el diff, son operaciones distintas. Tipos difíciles/anidados y fallos conservan el corpus de regresión; esta matriz numérica no demuestra equivalencia universal ni añade formatos al diff. Los hashes se complementan con la configuración READ_ONLY y negativos de escritura del corpus.

## Candidato y publicación

Candidato `20261206T210112419` desde `db40ffd26c68922e8b6d90906f55cb96b96dda57`: ZIP de **71.170.111 bytes**, SHA256 `C68B732D5E0B6AB6888737078D7AC1A60AD0C888F32CC2EA0E0B98B3AF851732`; 343 archivos / 171.204.377 bytes extraídos. Manifiesto SHA256 `A4998231E403F23757C94499A37DA45402B0C20059501E72849D03335308FDFD`. Round-trip, MIT, 48 avisos y guardas de paquetes/nativas correctos. ZIP inmutable; commits posteriores de documentación no lo reconstruyen.

[CI de la PR #35](https://github.com/v1kz25/data-diff-explorer/actions/runs/47846141875): correcta, **100/100 pruebas**, sin omitidas, compilación/análisis y publicación local correctos. La ejecución local del 06/12 también pasó 100/100 sin avisos/errores. La CI final se comprueba de nuevo si cambia el commit de la PR.

Smoke real del ZIP extraído el 07/12/2026 en Windows 11 de desarrollo build 26300: arranque vacío, carga del perfil sintético #13, reejecución explícita con hashes coincidentes y diff 1/1/1/0. Detalle distingue NULL/vacío e instante UTC. Filtro Modificadas muestra una coincidencia; Exportar JSON completo conserva las tres filas y UTC Z. Repetir destino muestra rechazo y conserva SHA256 del informe `2B24D010DAA518687B5BF496D3B9A320838CF03E6EC1E47D533CCF7185B9E20E`. SQLite sintético: catálogo/esquema y aviso de afinidad, sin descargas. Se observaron coreclr, DuckDB, Skia/HarfBuzz y sqlite_scanner cargados desde la carpeta extraída. Cierre 0; reapertura con fuentes/tablas/claves vacías y segundo cierre 0. Los 343 archivos del paquete, dos entradas DuckDB y la entrada SQLite conservan hashes; sin auxiliares de entrada. [Evidencia sin rutas privadas](evidence/second-prerelease-smoke.json).

El smoke nuevo es del equipo de desarrollo, no una nueva instalación limpia ni una repetición de la VM. `cleanMachineVerified=false` en candidate.json conserva ese límite; el archivo se creó antes del smoke y no se reescribe para aparentar otra validación. La matriz de lectores/pruebas automatizadas sigue separada de este smoke GUI. No se afirma una nueva auditoría completa DPI/lector de pantalla, firma o instalador. Los gates de #15 (mediciones comparables, CI, Windows desde paquete extraído y checksums/licencias) están cubiertos; distribución/mantenimiento y auditoría ampliada continúan en #17/#18.
 La evidencia de v0.1.0 se conserva separada en [distribución anterior](EXPERIMENTAL_CANDIDATE.md). Dependencias y revisión de avisos siguen fijadas: el empaquetador rechaza cambios del conjunto de paquetes/digests y cinco nativas. La revisión técnica no es opinión legal ni prueba de ausencia de vulnerabilidades.

`./scripts/dev.ps1 test` y `./scripts/package-candidate.ps1` usan assets preparados; `prepare` y `package-candidate.ps1 -PrepareNotices` son la preparación con red. No modificar el ZIP después de registrar su hash. Preparación en feature/15 desde develop; después release/0.2.0 hacia main y PR de sincronización hacia develop. El propietario autorizó publicar las versiones verificadas hasta v1.0.0; no auto-merge ni borrado de ramas.

Estabilización: release/0.2.0 hacia main; se distribuye el ZIP exacto anterior como prerelease [v0.2.0](https://github.com/v1kz25/data-diff-explorer/releases/tag/v0.2.0), acompañado de SHA256SUMS.txt y verification-win-x64.json. La sincronización main → develop usa otra PR. Próximo issue: #16, contratos y compatibilidad v1.0.0.
