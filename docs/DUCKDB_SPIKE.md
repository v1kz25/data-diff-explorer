# Spike #1: lectura read-only y comparación con DuckDB.NET

Referencia: [issue #1](https://github.com/v1kz25/data-diff-explorer/issues/1). Pruebas finales realizadas el 29 de noviembre de 2026 en Windows 11 x64. Este directorio contiene un experimento de consola aislado; todavía no hay aplicación ni GUI.

## Decisión

**CONTINUAR con C#/.NET 10, Avalonia y DuckDB.NET**, limitando el primer contrato a tablas planas con nombres/tipos compatibles y una clave explícita, completa y única. La lectura y el diff de los cuatro formatos se han ejecutado con fixtures sintéticos; esto no equivale a soporte general de cualquier archivo de esos formatos.

CSV necesita una configuración explícita de tipos, orden, delimitador y representación de NULL. Parquet anidado se puede leer, pero se rechaza en el comparador plano. SQLite queda condicionado a disponer de la extensión oficial preparada para la versión del motor y la arquitectura. Se rechazan conversiones implícitas, claves ambiguas y esquemas incompatibles. No hay bloqueo técnico demostrado para continuar con la preparación de la aplicación.

## Revisión inicial

`origin` apunta a `v1kz25/data-diff-explorer`. Árbol limpio al comenzar. `main` estaba en `ad44bf3`; `develop` en `4f581d2`, incluida la PR #5 de Gitflow. No había código previo ni otras PR abiertas. Los issues #1–#4 estaban abiertos. Se leyó el contenido completo de AGENTS, README, ROADMAP, DEVELOPMENT y #1. Se actualizó `develop` mediante fetch y fast-forward, creando `feature/1-duckdb-readonly-validation`. Se conservó la identidad Git existente.

## Versiones y licencias

| Componente | Versión elegida | Licencia y razón |
| --- | --- | --- |
| SDK .NET / runtime | 10.0.404 / 10.0.15, C# 14 | MIT y avisos de terceros incluidos por Microsoft. .NET 10 es LTS; compatible con Windows 11. SDK portátil local, sin instalador global. |
| DuckDB.NET.Data.Full | 1.5.6.1 | MIT. Versión estable examinada; se evitan las versiones 2.0 preliminares. API ADO.NET y configuración nativa. |
| DuckDB.NET.Bindings.Full / motor nativo | 1.5.6.1 / v1.5.6 | MIT. Incluye binario Windows x64; no hace falta instalar DuckDB CLI. |
| Apache.Arrow y Apache.Arrow.Scalars | 23.0.0 | Apache-2.0. Dependencias transitivas reales del provider; no se usan para cargar datasets en C#. |
| Extensión sqlite_scanner | 5274128 para v1.5.6/windows_amd64 | MIT; SQLite integrado es dominio público. Código de ese commit declara SQLite 3.38.1; esa versión procede del código, no de una consulta al runtime. |
| Parquet e ICU | incluidos en v1.5.6 | Parquet del motor MIT; ICU conserva sus avisos Unicode y de terceros. Se verificaron ambos como `STATICALLY_LINKED` con caché de extensiones vacía. |
| Avalonia (evaluación documental) | 12.2.0 | MIT. Release estable y target net10.0 verificados en código oficial. No se instala ni se crea GUI en este spike. |

El lockfile fija las cuatro dependencias NuGet y sus content hashes. La extensión SQLite instalada mide 23.757.334 bytes; SHA256 `8EA084754E9BA052E072B351E64A52B8DFC9498D1E0A18EF421C2C793C5AF2A1`. La PR no redistribuye estos binarios. Al distribuir la aplicación deberán conservarse los avisos de los paquetes y bibliotecas nativas; la licencia del proyecto sigue pendiente de decisión, sin añadir LICENSE.

Fuentes oficiales consultadas: [releases de DuckDB.NET](https://duckdb.net/docs/release-notes), [API y streaming](https://duckdb.net/docs/basic-usage), [configuración del provider fijado](https://github.com/Giorgi/DuckDB.NET/blob/1.5.6.1/DuckDB.NET.Data/DuckDBConnectionStringBuilder.cs), [política .NET](https://dotnet.microsoft.com/en-us/platform/support/policy), [metadatos de descarga .NET 10](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json), [licencia ICU del motor](https://github.com/duckdb/duckdb/blob/v1.5.6/extension/icu/third_party/icu/LICENSE), [licencia de SQLite](https://www.sqlite.org/copyright.html).

## Preparación y reproducción

Desde la raíz, con PowerShell y acceso a Internet únicamente en la preparación:

```powershell
./spikes/duckdb-readonly/prepare.ps1
./spikes/duckdb-readonly/run.ps1 -Rows 1000000
./spikes/duckdb-readonly/run.ps1 -Rows 5000000
```

`prepare.ps1` descarga el SDK portátil cuando falta, contrasta su SHA512 oficial, restaura con `--locked-mode` y NuGet público aislado, compila Release y ejecuta `INSTALL sqlite` en una caché del spike. SDK y paquetes quedan bajo `.tools`; la extensión bajo `spikes/duckdb-readonly/artifacts/extensions`. No modifica PATH, Git global, políticas de ejecución ni instala workloads o herramientas globales. No cambies la política de Windows si impide ejecutar scripts: solicita una alternativa autorizada.

`run.ps1` ejecuta directamente el binario compilado, sin restore/build/install ni servicios. No acepta rutas de datos ni SQL del usuario. Genera sus entradas sintéticas en un directorio nuevo y compara localmente con auto-install y auto-load desactivados. No se usaron cuentas de servicios, tarjetas, CI ni recursos facturables: coste adicional obligatorio 0 €.

Cada ejecución deja `artifacts/runs/<UTC>/inputs`, `work` y `results.json`. Se preservan para inspección y están ignorados en Git. No hay borrado automático. Los hashes se calculan en streaming. Los JSON publicados sustituyen rutas específicas del usuario por `<spike>` o `<inputs>`.

La prueba con caché vacía demuestra que `LOAD sqlite` falla y que Parquet/ICU ya están disponibles en este paquete nativo. SQLite necesita descarga inicial; su caché debe viajar con una distribución offline y validarse de nuevo al cambiar motor/arquitectura. No se debe copiar ciegamente la caché entre versiones. El modo local probado no es una auditoría de paquetes de red ni una garantía de aislamiento del sistema operativo.

## Matriz de formatos

Se crean dos archivos pequeños por formato, cinco filas por lado. La clave fija del experimento es `id BIGINT`. Hay además dos Parquet grandes para rendimiento.

| Formato | Lectura ejecutada | Resultado y límite |
| --- | --- | --- |
| CSV | `read_csv` con header, tipos y orden explícitos, `auto_detect=false`, `nullstr='\N'` | 1 alta, 1 baja, 1 modificación. NULL se distingue de `''`. El segundo archivo reordena columnas y expresa un instante con `+02` frente a UTC. No se validan todos los dialectos, codificaciones o inferencia automática. |
| Parquet | `read_parquet` | Mismos conteos sobre columnas planas. Se leen STRUCT y LIST con elemento NULL y se detecta un struct modificado mediante igualdad nativa. El contrato plano rechaza toda columna anidada; excluirla en el experimento es una elección explícita. MAP y variantes complejas no validados. |
| DuckDB | `ATTACH ... (READ_ONLY)` y conexión directa `access_mode=read_only` | Mismos conteos; tipos nativos conservados; columnas físicas reordenadas. Probadas bases creadas con v1.5.6, sin migraciones ni recuperación de WAL. |
| SQLite | `LOAD sqlite`, `ATTACH ... (TYPE SQLITE, READ_ONLY)` | Mismos conteos sobre tabla simple. Fechas/timestamps se preparan como texto ISO UTC; no se infieren zonas. El fixture reemplaza deliberadamente NaN por NULL: no se afirma preservación de NaN. Tipado dinámico arbitrario, tablas virtuales y bases activas con WAL no validados. |

## Casos y política de confianza

| Caso ejecutado | Resultado/política |
| --- | --- |
| Alta id=4, baja id=3, cambio NULL→vacío id=2 | Exactamente 1/1/1 en cada formato. Comparación columna a columna por nombre con `IS DISTINCT FROM`, sin hashes de filas susceptibles a colisiones. |
| Clave duplicada, NULL, vacía, NaN o columna id ausente | Rechazo antes del join; se necesita una clave válida. No se emparejan filas arbitrariamente. |
| Columnas reordenadas | Se acepta el mismo mapa nombre→tipo aunque cambie el orden. |
| Columna añadida/eliminada, BLOB frente a VARCHAR, BIGINT frente a DECIMAL | Rechazo de esquema. Se necesita un mapeo/conversión elegido explícitamente y una validación de pérdida. |
| NaN en valores CSV/Parquet/DuckDB | Preservado. Se verifica que DuckDB considera NaN=NaN; se adopta esa política exacta, sin tolerancias implícitas. |
| BIGINT por encima de 2^53 y DECIMAL | Consultas del motor distinguen enteros consecutivos y suman decimales exactamente. No prueban el transporte/renderizado futuro de todos los tipos en la UI. |
| DATE, TIMESTAMP y TIMESTAMPTZ | Valores importados comprobados en CSV/Parquet/DuckDB. Diferencia de un microsegundo comprobada en SQL. Instantes equivalentes con distinto offset se comparan iguales; zona/nombre/offset original no se conservan en TIMESTAMPTZ. |
| Timestamps SQLite | Solo comparación literal de texto ya normalizado por la preparación. Convertir texto/epoch a instante exigiría elección de formato y zona; no se considera inferido ni validado. |
| Anidados | Lectura nativa comprobada, diff plano rechazado hasta definir orden de listas, campos, precisión y representación. |

Las pruebas de claves/esquema adversas usan tablas temporales pequeñas derivadas de los CSV sintéticos y el mismo comparador. El PoC solo implementa una clave simple fija, igualdad exacta y nombres exactos; claves compuestas, collation, tolerancias numéricas, TIMESTAMP_NS, zonas locales ambiguas por DST y combinaciones entre formatos quedan fuera del contrato probado. Deben advertirse o rechazarse hasta tener política verificable.

## Evidencia read-only y archivos

La generación de fixtures es una fase intencionadamente writable. Tras cerrarla se toma el inventario SHA256/tamaño de **todos** los archivos de entrada. Las comparaciones usan una base coordinadora en memoria y temporales separados en `work`; las bases de entrada se adjuntan read-only.

Se observaron errores de modo read-only al intentar UPDATE y CREATE TABLE en ambas bases adjuntas, y DELETE en conexión DuckDB directa. Se contrastó `current_setting('access_mode')='read_only'`. El [código nativo exacto de sqlite_scanner 5274128](https://github.com/duckdb/duckdb-sqlite/blob/5274128/src/sqlite_db.cpp) convierte el modo en `SQLITE_OPEN_READONLY` y lo pasa a `sqlite3_open_v2`; así no se deduce la seguridad solo a partir del hash.

Los inventarios finales coinciden byte a byte en tamaño y SHA256, sin nuevos `-wal`, `-shm`, journals u otros archivos de entrada. Un FileSystemWatcher no observó cambios ni desbordamiento. No es una traza de syscalls: puede perder eventos y no demuestra ausencia absoluta de intentos de escritura. Las negativas observadas son precisamente intentos intencionados para comprobar el modo; fueron rechazadas por el motor.

Se abrió otro lector DuckDB read-only en el mismo proceso. Tras Dispose de todas las conexiones se adquirieron handles de lectura exclusivos (`FileShare.None`) sobre las diez entradas. No se probaron escritores de otros procesos, crashes, recuperación ni fuentes cambiantes. Para el alcance inicial se necesitan fuentes estáticas; una base activa o con recuperación pendiente debe rechazarse o requerir una copia coherente autorizada, sin eliminar sus auxiliares.

El acceso externo de DuckDB está habilitado para leer archivos locales; read-only no es un sandbox. El PoC usa exclusivamente SQL y rutas generados internamente, extensiones firmadas, sin extensiones comunitarias ni secretos persistentes. La aplicación deberá validar rutas locales, citar identificadores, parametrizar valores y evitar SQL arbitrario.

## Rendimiento medido

Equipo: AMD Ryzen 5 3600, 6 núcleos/12 hilos, Windows 11 Home build 26300 x64, RAM visible 25.676.767.232 bytes (~23,9 GiB). Se usan 2 threads DuckDB y `memory_limit='256MB'` (244,1 MiB). No se cambia configuración de Windows. El SDK usado ejecuta .NET 10.0.15.

Las cifras de las evidencias finales se incorporan junto a los JSON en `spikes/duckdb-readonly/evidence`. Se cronometran con Stopwatch el diff completo (DESCRIBE, validación de claves y agregado del full outer join) y una consulta de página independiente. La generación y el hash quedan fuera del intervalo. Los archivos acaban de generarse: caché del SO probablemente caliente, sin prueba de caché fría ni benchmark estadístico.

| Métrica | [1 millón por lado](../spikes/duckdb-readonly/evidence/results-1m.json) | [5 millones por lado](../spikes/duckdb-readonly/evidence/results-5m.json) |
| --- | ---: | ---: |
| Tamaño Parquet A / B (bytes) | 12.892.299 / 12.893.606 | 64.635.708 / 64.639.828 |
| Altas / bajas / modificaciones | 1 / 1 / 100 | 1 / 1 / 500 |
| Diff con validaciones (ms) | 403,775 | 3.087,880 |
| Página de 25 claves (ms) | 172,389 | 869,129 |
| Working set inicial (bytes) | 62.251.008 | 62.967.808 |
| Pico residente muestreado (bytes) | 141.512.704 | 335.319.040 |
| Pico privado muestreado (bytes) | 109.191.168 | 305.029.120 |
| Pico gestionado .NET muestreado (bytes) | 1.386.608 | 2.295.216 |
| Pico de temporales muestreado (bytes) | 0 | 115.834.880 |

Los temporales observados en el caso de 5 millones son archivos `duckdb_temp_storage_*.tmp` dentro de `work`, eliminados por DuckDB al cerrar la sesión; ninguno se creó en `inputs`. El tamaño Parquet es comprimido y no representa el volumen lógico descomprimido. Estas cifras son observaciones de ejecuciones concretas; la variación entre ejecuciones previas confirma que no son garantías de latencia.

Se muestrean cada 20 ms WorkingSet64 (RAM residente), PrivateMemorySize64 (memoria privada comprometida), GC.GetTotalMemory(false) y tamaño de temporales. Los picos pueden escaparse entre muestras y no son equivalentes entre sí; la memoria gestionada no incluye el motor nativo. El intervalo de muestreo abarca diff y página. El pico de vida del proceso puede incluir preparación y hashing. `memory_limit` no es un techo de la memoria total del proceso.

El plan guardado muestra scans Parquet y hash join dentro de DuckDB. C# recibe metadatos de esquema, tres conteos y 25 claves de una página: no materializa millones de filas en DataTable/List/Dictionary. La memoria del motor puede crecer y derramarse a disco; no se promete memoria constante. No se extrapolan resultados a otros tamaños, distribuciones, discos o equipos.

## Arquitectura y alcance inicial propuestos

Una UI Avalonia fina solicita a un servicio de comparación una sesión local con dos fuentes, esquema, clave y política explícita. Ese servicio posee una conexión DuckDB coordinadora, vistas/adjuntos read-only y un directorio de trabajo propio. Valida esquema y calidad antes de ejecutar joins; devuelve resúmenes y páginas acotadas. No se necesita servidor, ORM, servicio remoto ni Arrow como modelo de filas de la aplicación.

El diff probado es un FULL OUTER JOIN por clave con conteos FILTER y `IS DISTINCT FROM` por columna. La paginación demostrada usa `id > cursor ORDER BY id LIMIT 25` para claves modificadas comunes. Todavía no implementa navegación conjunta de altas/bajas/cambios, snapshot estable ni exportación. Una página acotada no evita escanear o ordenar mucha entrada; para navegación repetida se puede evaluar materializar diferencias en una base de trabajo separada, sin hacerlo todavía.

El provider materializa resultados por defecto: usar resultados acotados en SQL y `UseStreamingMode=true`; streaming de salida no elimina la memoria interna del join. Clave única y comparación exacta evitan emparejamientos ambiguos y colisiones de fingerprints.

Avalonia 12.2.0 permite Windows 11 y .NET 10 según su [código de targets](https://github.com/AvaloniaUI/Avalonia/blob/12.2.0/build/TargetFrameworks.props), [plataformas](https://docs.avaloniaui.net/docs/supported-platforms) y [licencia MIT](https://github.com/AvaloniaUI/Avalonia/blob/12.2.0/licence.md). Su [FAQ oficial](https://docs.avaloniaui.net/tools/faq) distingue framework gratuito y herramientas comerciales. Usar framework/controles libres y CLI, sin XPF, Parcel ni componentes que impongan pagos. Distribución mínima propuesta: carpeta/ZIP win-x64 self-contained con dependencias nativas, extensiones y avisos; no exige tienda, firma de pago o instalador comercial. Publicación y apertura real de la GUI quedan para #2; aún no hay distribución Avalonia verificada.

## Verificación y siguiente issue

Se ejecutaron restore bloqueado, build Release sin warnings/errores y el runner con 1 y 5 millones de filas por lado. Cada ejecución final pasó 55 comprobaciones del núcleo y 2 de integridad. Los reportes conservan configuraciones, schemas, errores esperados, hashes completos, plan y métricas; `passed=true` requiere completar casos y conservar fuentes sin eventos observados.

Siguiente recomendado: [#2, inicialización mínima Avalonia](https://github.com/v1kz25/data-diff-explorer/issues/2), tras revisar esta decisión. Prompt propuesto:

> Trabaja solo en #2 de v1kz25/data-diff-explorer. Lee AGENTS, README, ROADMAP, DEVELOPMENT, #2 y DUCKDB_SPIKE. Desde develop actualizado crea feature/2-avalonia-setup. Inicializa únicamente una aplicación Avalonia mínima .NET 10, con dependencias/versiones/licencias fijadas, separación mínima UI/servicio y prueba de arranque/publicación win-x64 gratuita y reproducible. Conserva el spike aislado. No implementes importación, comparación o exportación de los issues #3/#4. Registra comprobaciones ejecutadas y cualquier prueba manual pendiente, preparando PR hacia develop. No alteres identidad Git, LICENSE ni configuración global.
