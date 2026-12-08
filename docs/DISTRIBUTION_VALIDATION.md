# Distribución verificada — issue #18

El 08/12/2026 se completó el smoke offline del candidato exacto en Windows 11 x64. La [guía incluida en el ZIP](WINDOWS_DISTRIBUTION.md) explica instalación portable, actualización manual en otra carpeta, rollback, privacidad, requisitos y troubleshooting. No se añadieron dependencias ni componentes de pago.

## Artefacto inmutable

- Código compilado: `c2c31eaa10bf9b1d6b9babd1e8ecf6fdebecd2f7`, SDK 10.0.404, runtime 10.0.15, Version 1.0.0. La metadata no publica una release; el cierre estable corresponde a #19.
- ZIP `data-diff-explorer-1.0.0-win-x64.zip`: 71.175.245 bytes; SHA256 `F3B72C99DBAB1671D3053D6DFDC74926865B1145DE241FFD380EFCEA0F0CA8A2`.
- 344 archivos / 171.215.967 bytes extraídos; manifiesto SHA256 `E04CC1F36D2F0BB840CF0C02422B7196A432F614D70400D8D20B039246811A4F`.
- MIT elegida por el propietario; 48 avisos, SHA512 de archives NuGet reales y cinco nativas SHA256 verificados contra pins revisados. Véanse [dependencias](DEPENDENCIES.md) y [avisos](THIRD_PARTY_NOTICES.md). Sin cambios de bibliotecas respecto de la auditoría #17.

## Pruebas y alcance

[CI del código empaquetado](https://github.com/v1kz25/data-diff-explorer/actions/runs/47855646021): build/análisis sin errores, 115/115 MSTest, cero omitidas, ocho casos del verificador y publicación local correctos. La [evidencia del verificador](evidence/package-verifier-cases.json) incluye manifiesto/hash incorrectos, payload alterado, extra/ausente, traversal, duplicado y junction NTFS real; no solo un round-trip positivo. `scripts/verify-package.ps1` es compatible con PowerShell 5.1 y no exige cambiar execution policy.

[Smoke de la VM](evidence/windows-distribution-smoke.json): Windows 11 Enterprise Evaluation es-ES build 26300, VirtualBox 7.2.22, 6 GiB / 3 vCPU, host Ryzen 5 3600 y unos 24 GiB. La VM de laboratorio ya utilizada en v0.1 conserva su SO y carpetas antiguas; este paquete se extrajo en una carpeta nueva. No es otra reinstalación del SO. Se comprobó ausencia de ProgramFiles/dotnet, Guest Additions y vcruntime140.dll del sistema, adaptador desconectado, sin carpetas compartidas y token no elevado. No se instalaron runtimes ni SDK para esta prueba.

| Comprobación del ZIP exacto en VM | Resultado |
| --- | --- |
| SHA256 ZIP, manifiesto y cada archivo | Correctos; 344 archivos |
| Arranque vacío, selección explícita main.data/id por lado | Correctos |
| DuckDB con columnas reordenadas, validación y diff | 1 añadida / 1 eliminada / 1 modificada / 0 desconocidas |
| NULL frente a vacío y detalle de clave 2 | Distintos y visibles; instante UTC en vista previa |
| SQLite local, catálogo/esquema y aviso de afinidad | Correctos, scanner incluido cargado sin red |
| Cierre normal de la aplicación | Código 0 |
| Paquete, 8 entradas originales y 3 copias de fixtures en Documentos | Inventarios/tamaños/hashes idénticos antes/después, sin auxiliares nuevos en esas carpetas |

coreclr, DuckDB, Skia/HarfBuzz y sqlite_scanner se observaron cargados desde la carpeta del paquete. CSV/Parquet, exportación, perfiles, filtros y reapertura no se repitieron en esta sesión de VM: conservan el corpus y la evidencia Windows de #15/#17. No se les atribuye un smoke nuevo. El read-only combina estos inventarios con configuración READ_ONLY y negativos de escritura reales de la [auditoría #17](LOCAL_SAFETY_AUDIT.md); un hash por sí solo no prueba ausencia de intentos de escritura.

El laboratorio requirió corregir la entrada EFI del DVD y un lanzador del observador; VirtualBox/NEM puede fallar en memoria al apagar la VM, incluso tras completar la transferencia. No fue un crash de la aplicación: su cierre 0 y los inventarios se conservaron antes del apagado. No se modificaron VBS/Hyper-V, seguridad, políticas o configuración global del host para ocultarlo. Logs completos del laboratorio quedan locales y no se publican credenciales ni capturas del escritorio.

## Reproducción acotada

Preparar con red `./scripts/dev.ps1 prepare` y `./scripts/package-candidate.ps1 -PrepareNotices`; ejecutar `./scripts/ci.ps1` y `./scripts/package-candidate.ps1`. Después de la preparación, comparar y empaquetar usan assets locales. El empaquetador verifica archives/nativas/avisos, extrae el ZIP y comprueba el conjunto exacto. No promete ZIP byte-idéntico entre reconstrucciones; conservar el artefacto validado.

En Windows 11 x64 sin SDK/runtime adicional, desconectar la red, extraer todo en una carpeta nueva y verificar ZIP/manifiesto publicados. Abrir el exe como usuario normal; con fixtures sintéticos del spike elegir a.duckdb/b.duckdb, main.data/id, validar, comparar y comprobar 1/1/1/0 y detalle NULL/vacío. Cambiar una fuente a SQLite, elegir a.sqlite y main.data y comprobar catálogo/esquema/aviso. Cerrar, registrar exit code, comparar hashes y listado de aplicación/entradas antes/después. No usar archivos privados. La guía contiene requisitos y comandos de checksum sin cambios de políticas.

## Decisión y límites

Distribución portable viable para Windows 11 x64 y archivos confiables. Diff de filas exclusivamente DuckDB plano, hasta 32 columnas, texto/BLOB acotados, sin casts/tolerancias/anidados ni claves compuestas. Los otros tres formatos admiten esquema/muestra/clave. SQLite embebido 3.38.1 sigue siendo un riesgo de mantenimiento explícito; no se certifica aislamiento ante archivos nativos hostiles, firma, instalador, ARM/macOS/Linux ni accesibilidad/DPI universales. No se amplía el alcance.

Siguiente issue: #19. Prompt: «Completa el checklist estable con la evidencia de #18 y el ZIP inmutable F3B72C99…; comprueba bloqueantes y autorización existente, prepara release/1.0.0, PR a main, publicación del mismo artefacto y sincronización a develop. No reconstruyas el ZIP por cambios exclusivos de documentación ni inventes pruebas o formatos».