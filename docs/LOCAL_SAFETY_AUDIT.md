# Auditoría local, fallos y accesibilidad — issue #17

Fecha: 07/12/2026. Alcance: aplicación Windows 11 local, archivos de origen confiable, SQL fijo del programa y valores/cabeceras adversariales en fixtures sintéticos. Se revisan aperturas READ_ONLY, rutas, configuración, salida JSON, recuperación y controles accesibles. Sin dependencias nuevas, servicios ni cambios de Windows. La auditoría no convierte el proceso nativo en una frontera de aislamiento.

## Modelo y riesgos residuales

[DuckDB documenta](https://duckdb.org/security) que el motor se ejecuta con permisos del proceso y presupone SQL/archivos confiables; una estructura de archivo maliciosa puede hacer fallar el proceso o consumir recursos fuera de los límites del motor. El producto no admite SQL del usuario ni conexiones remotas y ahora muestra el alcance de confianza antes de abrir entradas. Para archivos de terceros no confiables haría falta aislamiento del SO; no se anuncia esa capacidad.

La [guía de SQLite para entradas no confiables](https://www.sqlite.org/security.html) recomienda defensas adicionales y distingue estructura de base y SQL. El scanner distribuido contiene SQLite 3.38.1 según su [cabecera fijada](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite/sqlite3.h); su [código de apertura](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite_db.cpp) usa SQLITE_OPEN_READONLY para acceso READ_ONLY. Es una versión antigua: no se afirma ausencia de vulnerabilidades ni que todos los avisos requieran SQL controlado por el usuario. No se han certificado en esta integración trusted_schema/DEFENSIVE/límites de heap de SQLite; un SET de DuckDB no sustituye esas APIs. No se intercambia una DLL/extensión por otra sin revisar ABI, avisos y hashes. Mantenimiento de las versiones nativas forma parte de #18; archivos estructuralmente hostiles siguen fuera del alcance admitido.

Consulta actual de avisos NuGet: `dotnet list DataDiffExplorer.slnx package --vulnerable --include-transitive --no-restore --format json`, con SDK/paquetes portátiles y feed oficial. No devolvió paquetes vulnerables para los cinco proyectos el 07/12. [Resumen sin rutas privadas](evidence/nuget-advisories-20261207.json). Este resultado solo cubre los IDs indexados por ese feed en esa fecha, no SQLite embebido, cada componente transitivo nativo ni el runtime como certificación. No se usa un escaneo vacío como prueba de seguridad universal.

Otros límites: sin sandbox del SO frente a código nativo/archivos maliciosos; sin garantía ante atacante local con los mismos permisos que sustituye directorios/archivos en carrera; hardlinks de entrada no demuestran identidad única; sin durabilidad/limpieza certificada tras crash o corte eléctrico; sin prueba exhaustiva de disco lleno, ACL complejas, DPI, alto contraste o lectores de pantalla. No se debilitan protecciones del host para ocultar estos límites.

## Correcciones y evidencia técnica

| Área | Comprobación y resultado |
| --- | --- |
| Rutas | Rechazo de ruta canónica UNC/dispositivo antes de consultar la unidad; cubre separadores `/` y `\\`, ADS y rutas relativas. Ancestros se inspeccionan desde la raíz y se rechazan reparse/offline antes de avanzar bajo ellos. |
| Carpeta desaparecida | Antes Attributes=-1 de un directorio ausente podía parecer reparse. Ahora DirectoryNotFoundException y mensaje recuperable; no se crea la carpeta/entrada. |
| Junction real NTFS | Fuente y destino JSON a través de junction propia rechazados, incluso con target bloqueado. Target/sentinel intactos; se elimina solo el enlace propio, nunca recursivamente el destino. |
| READ_ONLY real DuckDB/SQLite | Se consulta readonly=true de input. INSERT/CREATE contra la fuente y COPY externo fallan, archivo destino no creado y hashes/inventario intactos. Se contrasta modo/comportamiento, no solo hash. |
| Configuración | Tras completar configuración confiable/allowed_paths/ATTACH, lock_configuration=true en lector antiguo, sesiones de formato y diff. SET memory_limit no puede ampliar el techo; autoinstall/autoload siguen desactivados y extensiones fijadas. El helper interno de identidad de motor no procesa fuentes/SQL externos. |
| Lease de entrada | FileAccess.Read/FileShare.Read en sesiones de formato rechaza writer concurrente; perfiles retienen leases durante hash/validación/materialización. RowDiff vuelve a validar en transacción read-only y materializa fuera de entradas. |
| SQL/DDL | Identificadores citados, rutas escapadas tras validación y filtros/valores parametrizados. Corpus de nombres adversariales/tipos CSV inválidos y cursores ajenos sigue ejecutándose; no endpoint SQL general. |
| Vistas | Catálogo de tablas físicas y rechazo de vista DuckDB que referencia otro CSV; archivo referenciado bloqueado, no ejecutado. No se extrapola a protección frente a cualquier estructura SQLite virtual/maliciosa. |
| CSV/fórmulas | `=`, `+`, `-`, `@` se leen como strings literales VARCHAR, sin evaluación/cambio. NULL, vacío y NULL marker entre comillas distintos; JSON conserva texto como dato. No existe exportación CSV/Excel ni se promete proteger un pegado posterior en otras aplicaciones. |
| Fallos/cancelación/salida | Corpus: corruptos/bloqueados, WAL/journal, valores fuera de contrato, claves ambiguas, cancelación de creación/página/filtro/informe y destinos que aparecen en carrera. No sobrescritura, salto de filas ni resultado parcial fiable. |
| Recursos | Se conservan 256 MB de motor, 2 threads, 1 GB de temporales y límites de muestra/página/JSON/celdas. Pruebas de un millón de filas y límites de bytes/filas siguen pasando. Memoria total del proceso puede superar el motor; no aislamiento de un archivo hostil. |

## Accesibilidad y revisión Windows

Grupos de fuente con nombres izquierda/derecha en UI Automation; cada selector de tipo CSV incluye el nombre de su columna. Estado y conteos usan región viva Polite; diagnóstico esperado no muestra SQL nativo, trazas o credenciales. Nombres de filtros, ruta de perfil, exportación y detalle indican su finalidad; filas anuncian categoría/clave. No se usa solo color para representar categorías o fallos.

La revisión dispone ahora de scroll vertical exterior con ListBox de altura acotada (220) para conservar virtualización/página de 50 y no perder controles inferiores cuando falta alto; detalle de 120 con scroll. Etiquetas de filtros y opción larga del perfil envuelven texto. No se convierte la lista de 50 en un panel de filas sin límite.

Smoke real de la compilación local: ventana observada de 1142×932 píxeles en Windows 11 build 26300. Grupos y aviso de confianza presentes; ruta a carpeta ausente produce mensaje legible y permite cargar de nuevo. Recuperación por perfil válido, diff 1/1/1/0 y hash coincidente. Clic/flecha abajo cambia detalle id=2→3; Tab omite botones deshabilitados y alcanza ruta de exportación, después detalle de solo lectura. Cierre 0; stderr vacío, dos entradas DuckDB con hashes/inventario intactos. [Evidencia](evidence/local-safety-accessibility-smoke.json).

El intento de cambiar tamaño mediante bordes/menú nativo no cambió la geometría observada; no se afirma smoke a 800×640 ni cobertura DPI/alto contraste/Narrator completa. No se cambiaron ajustes de Windows. Esas limitaciones no se transforman en éxitos; validación del artefacto y requisitos de distribución se revisan en #18/#19. El smoke es de la compilación local, no del ZIP v0.2.0 anterior.

## Pruebas y reproducción

`./scripts/dev.ps1 test` en un proceso Windows normal ejecuta la junction real sin privilegios de administrador ni configurar modo desarrollador. El entorno sandbox restringido no permitió preparar la junction: primera suite 113/114; repetición fuera de esa restricción 114/114. Un nombre local duplicado introducido durante el ajuste de atributos produjo un error de compilación y se corrigió antes del build final. La mejora visual pasó 114/114 y después se añadió el caso CSV específico; la corrida final pasó **115/115 tests**, cero omitidos, 27 s, build sin avisos/errores el 07/12/2026. No se omite ni simula el caso de junction cuando no puede crearse. CI pública Windows estándar también debe ejecutar todos los casos sin skips.

La consulta NuGet requiere red como tarea de revisión/preparación, separada de test/run ya preparados. No modifica versiones/lockfiles ni instala globalmente. Logs completos quedan en .tools/security-17, ignorados; la evidencia publicada solo contiene nombres de proyectos, conteos y resultados sintéticos, sin rutas del perfil, SQL privado ni capturas.
