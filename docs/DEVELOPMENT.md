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

Aplicación inicial (#2), desde la raíz en PowerShell:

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

El runner falla con código distinto de cero si un caso no cumple lo esperado y guarda evidencia en `artifacts/runs`. Las entradas son exclusivamente sintéticas; se generan por ejecución y se conservan. No se ha configurado CI.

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
