# Versión estable v1.0.0 — issue #19

Decisión: continuar y distribuir el alcance comprobado de Windows 11 x64. No se encontraron bloqueantes abiertos para ese alcance. El propietario autorizó explícitamente publicar versiones y completar/fusionar el roadmap hasta v1.0.0; MIT fue elegida el 06/12/2026. La PR de este checklist y la de release deben tener checks correctos antes de fusionarse. No hay auto-merge ni borrado de ramas.

[Descargas y notas v1.0.0](https://github.com/v1kz25/data-diff-explorer/releases/tag/v1.0.0). La distribución conserva el ZIP verificado y los límites siguientes. [CI del checklist #41](https://github.com/v1kz25/data-diff-explorer/actions/runs/48045948943) correcta: 115 tests y ocho casos de paquete. La publicación y sincronización se verifican también en GitHub; esta guía no reconstruye el binario.

## Alcance estable

| Formato | Catálogo, esquema, muestra y clave | Diff de filas en la UI |
| --- | --- | --- |
| DuckDB | Sí, tablas físicas locales | Sí, contrato plano compatible |
| SQLite | Sí, scanner incluido, aviso de afinidad | No |
| CSV | Sí, tipos explícitos confirmados | No |
| Parquet | Sí; límites anidados documentados | No |

DuckDB: claves explícitas completas/únicas, columnas por nombre, texto binario, NULL distinto de vacío, NaN=NaN, ±0 equivalentes, timestamps con zona por instante UTC. Hasta 32 columnas, 4096 caracteres Unicode por texto, 4096 bytes BLOB, DECIMAL declarado hasta 28 dígitos y temporales finitos 0001–9999. Sin casts, tolerancias, claves compuestas, vistas, conexiones remotas o diff de anidados. Los rechazos/unknown no se presentan como igualdad. [Contrato completo](CONTRACTS.md).

Revisión paginada, filtros/búsqueda sobre el snapshot, detalle, cancelación, perfiles JSON locales y exportación JSON completa hasta 100.000 diferencias/256 MiB sin sobrescritura. La UI retiene páginas de 50 filas; el motor usa 256 MB y hasta 1 GB de spill, sin prometer un límite duro de memoria del proceso. Local/offline por defecto, sin servicios/cuentas ni coste adicional obligatorio.

## Identidad del artefacto

Se publica el ZIP inmutable validado en #18, sin reconstruirlo por estos cambios exclusivos de documentación:

- `data-diff-explorer-1.0.0-win-x64.zip`, 71.175.245 bytes.
- SHA256 `F3B72C99DBAB1671D3053D6DFDC74926865B1145DE241FFD380EFCEA0F0CA8A2`.
- Manifiesto SHA256 `E04CC1F36D2F0BB840CF0C02422B7196A432F614D70400D8D20B039246811A4F`; 344 archivos / 171.215.967 bytes extraídos.
- Código compilado `c2c31eaa10bf9b1d6b9babd1e8ecf6fdebecd2f7`. El tag de release incluye después la evidencia y el checklist; no se atribuye al ZIP una recompilación de ese tag. Comparar `src`, `scripts`, `tests`, `tools` y configuración de build con ese commit produce diff vacío antes de publicar.
- SDK 10.0.404 / runtime 10.0.15; Avalonia 12.2.0 y DuckDB.NET 1.5.6.1 / motor 1.5.6. [Dependencias, licencias y pins](DEPENDENCIES.md), [avisos de terceros](THIRD_PARTY_NOTICES.md).

El candidate.json original conserva `cleanMachineVerified=false` y `redistributionApproved=false` porque se creó antes del smoke/aprobación final. No se reescribe para cambiar la historia. La [evidencia posterior del paquete exacto](evidence/windows-distribution-smoke.json) y `verification-win-x64.json` de la release registran el resultado final.

## Checklist y evidencia

- [x] #1–#18 integrados secuencialmente; #18 cerrado tras [PR #40](https://github.com/v1kz25/data-diff-explorer/pull/40).
- [x] Feedback manual real del propietario en #3: selección/validación/reinicio correctos. Las revisiones siguientes tienen evidencia automatizada/visual registrada, sin sustituirla por supuestos.
- [x] [CI del código empaquetado](https://github.com/v1kz25/data-diff-explorer/actions/runs/47855646021) y [CI final #18](https://github.com/v1kz25/data-diff-explorer/actions/runs/48045244403): 115/115 tests, 0 omitidas, ocho casos del verificador, build/análisis/publicación correctos.
- [x] Golden históricos v0.1/v0.2 y perfil v0.2 conservados; semántica y rechazos del [#16](CONTRACTS.md).
- [x] READ_ONLY real, negativos de escritura/configuración, rutas/junctions, entradas adversariales y mensajes de error del [#17](LOCAL_SAFETY_AUDIT.md). Solo fixtures sintéticos.
- [x] [Smoke offline del ZIP exacto #18](DISTRIBUTION_VALIDATION.md): carpeta nueva en VM Windows 11 sin runtime/SDK/VC++/Guest Additions, usuario no elevado, DuckDB 1/1/1/0 y detalle, SQLite/aviso, cierre 0, paquete y entradas intactos. VM apagada normalmente al finalizar. La VM reutiliza el SO de laboratorio de v0.1; no se reclama otra reinstalación.
- [x] Exportación/perfiles/filtros/reapertura y matriz numérica de cuatro lectores conservan su [evidencia #15](SECOND_PRERELEASE.md); no se inventa una repetición de todos ellos en la VM del ZIP 1.0.0.
- [x] Rendimiento medido y límites de memoria explícitos en #14/#15; sin extrapolación ni promesas de tamaños/máquinas no probados.
- [x] MIT, 48 avisos, SHA512 de archives NuGet reales y cinco nativas SHA256 verificados. Ejecución sin descargas de extensiones. Preparación con red separada de ejecución local.
- [x] [Guía de usuario offline](WINDOWS_DISTRIBUTION.md) incluida, instalación completa, actualización manual en otra carpeta, rollback y troubleshooting sin cambiar políticas de Windows.
- [x] Consentimiento de publicación/fusiones hasta v1.0.0 existente; identidad Git conservada, sin trailers de IA, secretos, runners facturables o servicios nuevos.

## Riesgos aceptados y límites de la decisión

Solo archivos de origen confiable: read-only no aísla parsers nativos maliciosos. SQLite embebido 3.38.1 tiene riesgo de mantenimiento explícito; no se certifica ausencia de vulnerabilidades ni cobertura de componentes internos por el feed NuGet. No hay firma de código, instalador, auto-updater, sandbox del SO, recuperación de sesión, certificación DPI/lector de pantalla completa ni soporte probado ARM/macOS/Linux. VirtualBox/NEM mostró fallos al apagar sesiones de preparación; el último apagado fue normal y la evidencia de aplicación se registró antes. No se cambió la seguridad del host.

Estos límites reducen el contrato inicial; no quedan presentados como futuras funciones comprometidas. La estabilidad se refiere al corpus y los entornos medidos, no a compatibilidad universal. La publicación no amplía los formatos de diff.

## Publicación y comprobación final

1. Integrar este issue hacia develop con PR y CI correcta. Crear `release/1.0.0` desde develop, solo estabilización/documentación, PR hacia main y checks correctos.
2. Confirmar que no cambió código/configuración respecto del commit compilado, SHA256 del ZIP y manifiesto, licencia/avisos y ausencia de credenciales en los tres assets públicos.
3. Crear tag anotado `v1.0.0` sobre el commit integrado en main, sin force. Publicar como release estable con el ZIP exacto, SHA256SUMS.txt y verification-win-x64.json; no subir logs privados de VM ni fixtures del usuario.
4. Comprobar en la API de GitHub que el digest remoto del ZIP coincide con el SHA256 anterior, y que draft/prerelease son false. Sin reconstruir el artefacto.
5. Sincronizar main hacia develop mediante otra PR verificada, conservar ramas y cerrar #19. Confirmar que no quedan issues/PRs abiertos del roadmap existente. No iniciar funciones/versiones posteriores automáticamente.

Reproducción técnica y manual: [validación de distribución](DISTRIBUTION_VALIDATION.md), `./scripts/ci.ps1`, `./scripts/package-candidate.ps1` y `scripts/verify-package.ps1`. Las instrucciones distinguen preparación con red, ejecución local, archivos exactos y alcance de cada prueba.

Siguiente issue recomendado: ninguno obligatorio para terminar este roadmap. Tras feedback de v1.0.0, el propietario podrá elegir una corrección concreta o una ampliación. Prompt de mantenimiento: «Reproduce el problema reportado sobre v1.0.0 con un fixture sintético, abre un único issue, revisa contrato/seguridad/dependencias y prepara una PR acotada; no prometas formatos nuevos ni alteres el ZIP publicado».
