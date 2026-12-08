# Windows portable: instalación, uso y mantenimiento

Esta guía se incluye como USER-GUIDE.txt en el paquete. Objetivo Windows 11 x64, aplicación local sin cuenta, servidores ni coste obligatorio. Consulta las notas de descarga para saber si una distribución es prerelease o estable; el número del ejecutable por sí solo no demuestra revisión/aprobación. No se reclama macOS/Linux, ARM64, instalador ni firma de código.

## Instalar desde cero

1. Descarga el ZIP de la versión elegida y SHA256SUMS.txt desde Releases del repositorio v1kz25/data-diff-explorer. Conserva el hash publicado y consulta las notas/evidencia de esa versión.
2. En PowerShell de Windows, `Get-FileHash -Algorithm SHA256 'C:\Descargas\data-diff-explorer-1.0.0-win-x64.zip'` y compara los 64 dígitos con SHA256SUMS/notas. Este comando no exige ejecutar scripts ni cambiar políticas. Un checksum del mismo servidor identifica contenido; no es una firma independiente del editor.
3. Extrae TODO el ZIP con Extraer todo del Explorador en una carpeta nueva local y escribible, por ejemplo `C:\Apps\DataDiffExplorer-1.0.0`. No mezcles versiones ni extraigas sobre datasets/perfiles/informes. No ejecutes el exe suelto dentro del ZIP ni copies solo sus DLL.
4. Abre DataDiffExplorer.Desktop.exe. Incluye runtime .NET 10.0.15, Avalonia, DuckDB y scanner SQLite verificado. No requiere SDK, .NET adicional, VC++ redistribuible instalado, permisos de administrador, servicio ni registro global. No hay descarga de extensiones en ejecución.
5. Mantén datasets/perfiles/informes en carpetas separadas. Empieza por dos archivos sintéticos de origen conocido. La selección inicial queda vacía; no reabre archivos automáticamente.

Si Windows muestra una advertencia de reputación/firma, el paquete no tiene certificado de firma. Verifica origen y checksum y respeta la política del equipo; la guía no prescribe desactivar antivirus, SmartScreen, controles de Windows, cambiar execution policy o instalar certificados. Si un control impide ejecutar, conserva el diagnóstico y consulta al administrador del equipo. No se solicita tarjeta ni compra de licencia de UI.

## Comparar sin modificar entradas

Elige formato y ruta local por lado, carga, selecciona tabla física y clave explícita y valida. CSV necesita tipos explícitos confirmados. CSV/Parquet/SQLite/DuckDB permiten esquema y clave; el diff de filas de esta versión acepta únicamente DuckDB plano compatible. No se comparan vistas, conexiones remotas o anidados. Abre solo archivos de origen confiable: READ_ONLY protege la operación normal, no aísla estructuras nativas maliciosas.

Comparar genera un snapshot local estable y revalida esquema/claves/valores. Clave ausente/duplicada y tipo/rango no admitido bloquean el resultado; desconocido no significa cero cambios. Texto binario, NULL distinto de vacío, NaN=NaN y ±0 equivalentes, DECIMAL declarado hasta 28 dígitos, temporales finitos 0001–9999 y TIMESTAMPTZ como instante UTC. Hasta 32 columnas, 4096 caracteres Unicode por texto y 4096 bytes BLOB; sin casts/tolerancias o claves compuestas.

En Diferencias hay hasta 50 filas por página, detalle seleccionable/copiable, anterior/siguiente y cancelar. Categoría/columna modificada y búsqueda literal VARCHAR hasta 256 unidades UTF-16 filtran TODO el snapshot. Aplicar publica el nuevo resumen/página; cancelar conserva la vista anterior. Los totales globales se muestran aparte. Tab/flechas/Enter permiten navegar; el panel se desplaza si no cabe en alto. No se certifican todos los lectores de pantalla/DPI.

Exportar JSON completo escribe un archivo nuevo con TODAS las diferencias del snapshot, incluso si la revisión está filtrada. Máximo 100.000 diferencias y 256 MiB; nunca sobrescribe o trunca. Incluye datos del diff: revisa antes de compartir. Cerrar elimina el snapshot normal; informes guardados permanecen donde tú elegiste. No existe exportación CSV/Excel ni ejecución de fórmulas.

Perfiles guarda únicamente configuración DuckDB y evidencia SHA256/tamaño, no filas. Indica ruta .json nueva en una carpeta existente. Cargar solo lee el JSON; Reejecutar abre/verifica las fuentes explícitamente. Hash cambiado bloquea por defecto; aceptar cambios es una decisión por intento y no omite revalidación de esquema/claves. Motor/política/versión/esquema incompatibles no se migran silenciosamente. Rutas/nombres/hashes son metadatos: mantener locales o revisar antes de compartir.

## Actualización manual y rollback

No hay auto-updater ni tareas programadas. Cierra la aplicación y conserva ZIP, checksum y carpeta de la versión anterior. Guarda perfiles/informes fuera de la carpeta de aplicación. Descarga/verifica y extrae la nueva versión en OTRA carpeta; nunca reemplaces nativas cargadas ni mezcles archivos. Prueba primero fixtures sintéticos y después tus archivos confiables. No se modifican formatos de datos de entrada para actualizar la aplicación.

Para volver atrás, cierra la versión nueva y abre el exe de la carpeta anterior verificada. Se conservan tus perfiles/informes originales; cualquier perfil nuevo debe guardarse con nombre distinto. Un motor viejo puede rechazar bases creadas por otro motor: no se promete downgrade de DuckDB ni recuperación de precisión perdida. Los perfiles v1 fijan motor/política; si difieren, revisa y crea un perfil nuevo, no borres la evidencia antigua. Los informes v1 siguen siendo JSON autónomo; la aplicación no los importa como proyectos.

Desinstalar es cerrar y retirar SOLO la carpeta de esa versión portable cuando ya no se necesite. No borres carpetas de datasets/perfiles/informes ni temporales ajenos. El programa no instala servicios ni modifica PATH/registro global. Un crash puede dejar un workspace temporal propio; no hay recuperación ni limpieza indiscriminada de temporales del usuario.

## Troubleshooting

- Falta DLL/runtime/extensión o no arranca: verifica ZIP/manifest y extrae completo en carpeta nueva; no descargues DLL sueltas. Conserva texto del error, versión y checksum sin adjuntar datos privados.
- Archivo bloqueado/WAL/journal: cierra el escritor y usa una copia estática coherente generada por su herramienta; no elimines auxiliares para forzar apertura ni cambies a read-write.
- Ruta inválida: local absoluta, sin UNC/red, dispositivos, ADS, symlinks/junctions ni archivos que requieran hidratación remota. Usa una carpeta ya existente para informes/perfiles. Un destino existente requiere otro nombre.
- Formato/tipo/clave no admitido: revisa configuración y copia sintética. No hay inferencia/casts, skip de filas corruptas o diff parcial fiable.
- Memoria/tiempo: el motor usa 256 MB, 2 threads y hasta 1 GB de temporales; el proceso y los archivos pueden requerir más. Usa disco local con espacio para el snapshot y evita otras cargas. No se promete tamaño máximo universal ni techo de memoria del proceso.
- Perfil bloqueado tras actualizar: motor/política o contenido físico cambió; revisar antes de aceptar. Nunca aceptar cambios para ocultar esquema incompatible/duplicados.

## Verificación avanzada y mantenimiento

El manifiesto SHA256-MANIFEST.json enumera los archivos, salvo él mismo. Su hash externo está en candidate/verification y notas de versión. En el repositorio, `scripts/verify-package.ps1 -Directory <ruta-absoluta-extraída> -ExpectedManifestSha256 <hash-oficial>` verifica tamaño/hash, conjunto exacto de archivos y rechaza enlaces/extra/ausentes/rutas inseguras. Compatible con PowerShell 5.1; si la política local bloquea scripts, no la cambies para ejecutar esta herramienta. El empaquetador de desarrollo usa PowerShell 7 ya disponible y SDK/paquetes portátiles preparados.

Preparación con red: scripts/dev.ps1 prepare y package-candidate.ps1 -PrepareNotices, solo cachés del repositorio y fuentes oficiales fijadas. Ejecución/empaquetado posterior sin restore/descargas. SDK 10.0.404, runtime 10.0.15, lockfiles, NuGet.Config y avisos/hash fijados; el empaquetador calcula SHA512 de los archivos .nupkg preparados y SHA256 de las cinco nativas revisadas, además de comprobar sus pins. No certifica una caché extraída frente a un atacante local con los mismos permisos. La reconstrucción y round-trip son reproducibles como procedimiento, no se promete ZIP byte-idéntico entre máquinas/timestamps. No se reconstruye un ZIP ya validado para su publicación.

Cada actualización de dependencias exige revisar necesidad, licencia, Windows x64, avisos/advisories oficiales y compatibilidad real; ajustar lockfiles, hashes de paquetes/nativas y avisos; ejecutar corpus, empaquetar y probar el ZIP exacto en Windows. Las extensiones deben coincidir con la ABI/revisión DuckDB; no habilitar auto-install/autoload ni sustituir binarios sin verificar. SQLite embebido 3.38.1 es antiguo: el feed NuGet no cubre sus componentes internos y no certifica seguridad. La distribución admite solo archivos confiables, sin sandbox del SO; no se anuncia protección contra estructuras hostiles. Ante riesgo demostrado en un flujo soportado, corregir/actualizar o reducir ese flujo antes de publicarlo y documentar la decisión; nunca ocultar un bloqueo con una promesa de compatibilidad.

Proyecto MIT, Copyright (c) 2026 Pablo Viqueira. LICENSE y third-party/ contienen términos/NOTICE de los componentes; no todos son MIT. La revisión de atribuciones es técnica, no opinión legal ni SBOM de enlace. Publicación, tags y merges requieren autorización del propietario y checks correctos. Solo CI estándar gratuita del repositorio público, sin servicios o runners facturables. Los resultados del paquete exacto se registran en la evidencia del issue #18/#19.
