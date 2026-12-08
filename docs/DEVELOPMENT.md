# Desarrollo — data-diff-explorer

## Estado

El issue #1 aporta un PoC de consola aislado en `spikes/duckdb-readonly`. El #2 crea una ventana Avalonia y lectura de metadatos DuckDB read-only. Consultar [decisión del spike](DUCKDB_SPIKE.md); sus resultados son históricos y el estado posterior se describe aquí.

## Entorno propuesto

- Windows 11; Git, GitHub CLI (`gh`), Codex en desktop/VS Code/CLI.
- Stack recomendado por el spike: .NET 10, Avalonia 12.2.0 y DuckDB.NET 1.5.6.1. El SDK portátil y las dependencias del PoC se preparan dentro del repositorio.
- Sin hosting, cuentas de servicios comerciales, API keys ni infraestructura de pago.

## Flujo de trabajo

1. Leer AGENTS.md, roadmap y el issue activo.
2. Crear `feature/<issue>-<nombre>` desde `develop` para una única tarea (Gitflow).
3. Implementar sólo su alcance y tests; revisar dependencias/licencias.
4. Ejecutar y registrar pruebas; comprobar Git diff y la identidad Git.
5. Proponer Pull Request; no fusionarla sin permiso.
6. Actualizar el README únicamente para funciones realmente disponibles.

## Tests y comandos

El #6 añade lectores Core para los cuatro formatos; ver [contrato y pruebas](LOCAL_READERS.md). Preparación con red: `scripts/dev.ps1 prepare` restaura, compila ReaderSetup e instala/verifica SQLite en la caché del repositorio. Test/run/publish usan exclusivamente assets preparados. La publicación local incluye el binario SQLite verificado. La UI del #7 integra los cuatro lectores para seleccionar fuentes y validar esquema/clave; consultar [flujo y smoke](DATASET_SELECTION.md). El #8 conecta la [revisión paginada](DIFF_REVIEW.md) exclusivamente a tablas DuckDB planas compatibles, sin ampliar lectores ni añadir dependencias.

El #4 incorpora `RowDiffSession` en Core, sin cambios de interfaz. Ver [contrato, tests, mediciones y reproducción](ROW_DIFF.md). La suite completa pasa 25 tests; no requiere prueba manual de GUI para este issue.

El #9 añade [informe JSON local](LOCAL_REPORT.md), sin nuevas dependencias. Se exporta únicamente desde un snapshot válido y completo; el destino se escribe por páginas, sin sobrescribir entradas ni archivos existentes. Los tests golden/Unicode/cultura, cancelación, límites y carrera de destino usan fixtures sintéticos. Los números de pruebas de #2/#3/#4 conservados debajo son históricos.

El #10 añade [CI Windows y corpus de regresión](CI.md). `scripts/ci.ps1` es el mismo punto de entrada local y de GitHub: prepara herramientas, compila con analizadores SDK 10.0 y avisos como errores, ejecuta tests con TRX/resumen y verifica una publicación self-contained local. No sube binarios, datasets ni artefactos y no hace releases.

El #11 prepara un [candidato experimental local](EXPERIMENTAL_CANDIDATE.md). `scripts/package-candidate.ps1 -PrepareNotices` descarga únicamente avisos fijados por commit/hash; después `scripts/package-candidate.ps1` publica sin restore, empaqueta, extrae y verifica checksums. No sube el ZIP ni crea tags/releases. El 06/12/2026 se completó el smoke del ZIP exacto en una VM Windows 11 sin SDK/runtime adicional, con diff/exportación, lectores offline y hashes/inventarios intactos; ver la evidencia en esa guía. El propietario confirmó MIT el 06/12/2026 y el empaquetador incluye LICENSE en los siguientes candidatos. La revisión técnica de terceros queda fijada por versiones/digests y cinco nativas; ver THIRD_PARTY_NOTICES.md y su alcance. El ZIP final con MIT también se probó en esa VM: validación DuckDB, diff/detalle 1/1/1, cierre 0 y 343 archivos/8 entradas intactos. La evidencia histórica de exportación/cuatro lectores/reapertura se mantiene separada. El propietario autorizó publicar v0.1.0 y continuar secuencialmente hasta v1.0.0 con PRs verificadas.

El #12 define la [política y matriz de valores especiales](SPECIAL_VALUES.md): BLOB de hasta 4096 bytes separado del stream nativo, DECIMAL declarado hasta 28 dígitos, temporales finitos 0001–9999 y UTC explícito; exportación Base64/Z. Sin nuevas dependencias, sin ampliar formatos de diff ni controles de GUI. Validación local: 78/78 tests, 0 omitidos, build sin avisos/errores. La VM de v0.1.0 conserva su alcance histórico; estos binarios se distribuirán y validarán en #15.

El #13 incorpora [perfiles locales y reejecución](PROFILES.md), inicialmente para DuckDB plano. Metadatos versionados/acotados, sin filas, carga sin abrir fuentes y reejecución con SHA256, validación nueva y handles de lectura durante la materialización. 94/94 tests y smoke GUI de guardado/carga/reinicio/reejecución 1/1/1, cierres 0 y hashes intactos. Sin dependencias nuevas ni configuración global. La distribución v0.2.0 sigue en #15.

El #14 incorpora [filtros y navegación](FILTERED_REVIEW.md), sin dependencias nuevas: consultas parametrizadas sobre el snapshot, búsqueda VARCHAR literal hasta 256 unidades UTF-16, resúmenes exactos y página anterior por keyset inverso. Suite de 100 tests, medición aislada de un millón de filas y smoke GUI/teclado con cierre 0 y hashes intactos. Exportar conserva el informe completo.

El #15 prepara [segunda prerelease v0.2.0](SECOND_PRERELEASE.md): benchmarks comparables offline con v0.1.0, cuatro lectores en dos tamaños y candidato exacto con checksum/avisos verificados. CI 100/100 y smoke Windows del paquete extraído con perfiles, filtros, exportación completa/rechazo de sobrescritura, SQLite y reapertura vacía; cierres 0 e inventarios intactos. La VM de v0.1.0 no se atribuye al nuevo ZIP.

El #16 fija [contratos públicos y compatibilidad](CONTRACTS.md). Goldens históricos de v0.1/v0.2, perfil relativo v0.2, errores/unknown y validador histórico alineado a claves binarias C. Validación local el 07/12/2026: 105/105 tests, cero omitidos, build sin avisos/errores; sin GUI ni nuevas dependencias. El formato de informe y de perfil se conservan; no se publica todavía v1.0.0.

El #17 aporta [auditoría local y accesibilidad](LOCAL_SAFETY_AUDIT.md): pruebas reales de junctions en Windows normal, READ_ONLY DuckDB/SQLite, bloqueo de configuración, rutas canónicas y CSV como texto inerte. Nuevas regiones/grupos accesibles y revisión con teclado; límites nativos/mantenimiento y smoke mínimo no verificado quedan explícitos. Sin nuevas dependencias ni cambios de configuración global.

El #18 completa la [validación de distribución](DISTRIBUTION_VALIDATION.md): 115 tests y ocho casos de paquete, smoke del ZIP exacto 1.0.0 offline en VM Windows 11, DuckDB 1/1/1/0, SQLite, cierre 0 e inventarios intactos. No se reconstruye el ZIP tras documentar evidencia; #19 completa la publicación estable.

El #19 documenta el [candidato estable](STABLE_RELEASE.md), evidencia, límites y secuencia de publicación del mismo ZIP. Los cambios de documentación no reconstruyen el artefacto; tag y código compilado quedan diferenciados.

Validación #3: código y 13 tests correctos. El 01/12/2026 el usuario completó el smoke manual: apertura de a.duckdb/b.duckdb, selección explícita de main.data/id, claves únicas y completas, esquemas compatibles con columnas reordenadas, e invalidación al reabrir una fuente. Las capturas mostraron el resultado esperado y el usuario confirmó que también funcionó el reinicio de selección. La automatización anterior no había logrado rellenar el selector nativo; ese bloqueo queda resuelto por la prueba manual. No se publican las capturas del escritorio.

Reproducción del smoke con los fixtures sintéticos del spike:

1. Ejecutar `./scripts/dev.ps1 test` y `./scripts/dev.ps1 run`.
2. Abrir a la izquierda `a.duckdb` y a la derecha `b.duckdb` de `spikes/duckdb-readonly/artifacts/runs/20261129T011242077/inputs`. Si no existen, preparar y ejecutar el spike con al menos 300000 filas para generar un par nuevo.
3. Elegir `main.data` en ambos lados. Deben verse los seis tipos de columna; elegir `id` explícitamente en ambas claves. Antes de seleccionarlas, el botón de validación debe estar deshabilitado.
4. Validar: debe indicar claves únicas/completas y columnas reordenadas, sin cambios falsos de columnas ni diff de filas. Cambiar un archivo o tabla debe invalidar el mapping anterior. Cerrar la ventana.

El servicio del #3 distingue altas/bajas de columnas, cambios de tipo y nulabilidad por nombre exacto; el orden físico se informa aparte. No ejecuta vistas. La clave inicial es una columna por lado, cuyos nombres pueden diferir; ambos tipos deben coincidir exactamente y pertenecer a tipos enteros, decimal, texto o fecha/timestamp. Se rechazan flotantes/anidados. NULL y texto vacío cuentan como ausentes, y los duplicados se cuentan como grupos; cualquier ambigüedad bloquea la validación. No se infiere una clave ni se hacen casts silenciosos. Claves compuestas, normalización, tolerancias y otros formatos siguen fuera del #3.

Los esquemas se revalidan en una transacción read-only antes de contar claves para rechazar descriptores obsoletos o fabricados. Las consultas de existencia usan parámetros y los identificadores se citan por separado, incluso con puntos/comillas. Los tests cubren esos casos, tipos incompatibles, mapping de nombres distintos, NULL/vacío, duplicados, nulabilidad y orden, invalidación de selección y conservación de hash/inventario/handles. No hay nuevas dependencias.

Cada operación usa un directorio temporal privado fuera de la entrada, límite DuckDB 256 MB, 2 threads y hasta 1 GB de temporales; la memoria total del proceso puede superar el límite del motor. DuckDB impidió configurar `temp_directory` con acceso externo ya desactivado en la cadena: se corrigió configurando primero el directorio y desactivando el acceso externo mediante SQL fijo **antes** de exponer la conexión. La primera suite tras añadir esa configuración falló; tras la corrección los 13 tests pasaron y no quedaron directorios `data-diff-work-*` de esa ejecución. Los temporales los libera DuckDB y se elimina solo el directorio propio vacío. Las fuentes deben permanecer estáticas; esta validación no es una autorización persistente para un diff posterior sin revalidación.

Aplicación inicial (#2), desde la raíz en PowerShell:

Si PowerShell 5.1 bloquea scripts, abrir la aplicación directamente sin cambiar la política de Windows:

```powershell
.\.tools\dotnet\dotnet.exe .\src\DataDiffExplorer.Desktop\bin\Release\net10.0\DataDiffExplorer.Desktop.dll
```

```powershell
./scripts/dev.ps1 prepare # descarga SDK portátil si falta y restaura con lockfiles; requiere red
./scripts/dev.ps1 test    # build Release y dotnet test sin restore
./scripts/dev.ps1 run     # abre la ventana; sin restore ni servicios
./scripts/dev.ps1 publish # carpeta self-contained en .tools/publish/win-x64; sin restore
```

El script prepara exclusivamente `.tools`, variables del proceso y paquetes locales; no instala globalmente ni cambia políticas de Windows. El SDK fijado es 10.0.404. La preparación obtiene también los assets win-x64 para poder publicar localmente después. Para un SDK ya instalado se pueden ejecutar los mismos comandos dotnet de `scripts/dev.ps1` respetando global.json. El script usa compilación serial y sin servidor C# compartido: la compilación paralela inicial se canceló en el entorno restringido, mientras que esa modalidad pasó.

Estructura mínima: `Core` contiene el lector de catálogo; `Desktop` contiene vista y viewmodel con INotifyPropertyChanged; `Tests` contiene MSTest. El code-behind se limita al selector nativo, y el lector se inyecta mediante una interfaz pequeña. No se añade framework MVVM/DI ni conexión global. El trabajo de catálogo se ejecuta fuera del hilo UI, abre una conexión read-only por operación y la cierra antes de devolver metadatos acotados.

La carga inicial acepta una ruta local absoluta de un archivo existente, rechaza UNC/unidades de red y desactiva acceso externo, auto-install, auto-load y secretos persistentes. No ejecuta vistas, SQL del usuario ni obtiene filas. El hardening de enlaces, fuentes cambiantes y otros formatos pertenece a los issues de lectores/seguridad; esta base no garantiza aislamiento frente a archivos maliciosos.

Validación #2 (29/11/2026): build Release correcto sin warnings/errores; 6 tests pasaron (catálogo sintético/hash/inventario/liberación, archivo ausente sin creación, tres rutas rechazadas, recuperación ante archivo inválido). Publicación self-contained win-x64 correcta. Smoke visual realizado mediante computer-use: ventana legible, selector abierto, carga de `a.duckdb` sintético, estado `solo lectura`, tabla `main.data`, botón recuperado y cierre correcto. Hash del fixture idéntico después. No se abrieron datos privados. No queda prueba manual del usuario necesaria para el alcance #2; no se ha validado instalación en otra máquina, DPI/accesibilidad completos ni despliegue firmado.

La publicación es una carpeta local de unos 251 MB, con runtime y bibliotecas nativas; no se publica un release ni instalador. No requiere runtime instalado en destino. Solo Windows x64 está probado. No usar trimming/AOT/single-file hasta validar DuckDB y resolución de nativas. No se usa XPF, Parcel, TreeDataGrid comercial o herramientas con licencia de pago. Consultar [dependencias](DEPENDENCIES.md).

Comandos verificados del spike desde la raíz, en PowerShell:

```powershell
./spikes/duckdb-readonly/prepare.ps1 # preparación con red, SDK 10.0.404 local
./spikes/duckdb-readonly/run.ps1 -Rows 1000000 # ejecución local sin restore/install
./spikes/duckdb-readonly/run.ps1 -Rows 5000000
```

El runner del spike falla con código distinto de cero si un caso no cumple lo esperado y guarda evidencia en `artifacts/runs`. Las entradas son exclusivamente sintéticas; se generan por ejecución y se conservan. El CI del #10 ejecuta el corpus de la aplicación; no vuelve a ejecutar automáticamente todo el spike histórico.

## Gitflow

- `main`: versiones estables; rama predeterminada. No trabajar directamente en ella después de la preparación inicial.
- `develop`: integración de la próxima versión; punto de partida de tareas y spikes.
- `feature/<issue>-<nombre>`: una tarea pequeña o spike del issue activo, creada desde `develop`; PR hacia `develop`. No avanzar al siguiente issue.
- `release/<version>`: estabilización de una versión desde `develop`; solo correcciones, pruebas y documentación. PR hacia `main` y sincronización posterior hacia `develop` mediante otra PR.
- `hotfix/<issue>-<nombre>`: corrección urgente de una versión publicada, desde `main`; PR hacia `main` y otra hacia `develop` para propagar la corrección.
- Preparación de ramas y PRs autorizada dentro del issue activo. Toda fusión requiere aprobación explícita del usuario. No habilitar auto-merge.
- No hacer force push, rebase de ramas compartidas, ni eliminar ramas. Si la interfaz ofrece eliminar la rama tras fusionar, desactivar esa opción.
- Usar Git y GitHub CLI estándar; no se necesita instalar una extensión Gitflow ni añadir servicios o pipelines.
- Antes de una PR: revisar diff, pruebas relevantes, identidad Git y ausencia de secretos. Registrar resultados y bloqueos reales.
