# Roadmap — data-diff-explorer

Hay un [PoC aislado del issue #1](DUCKDB_SPIKE.md), una ventana básica del #2, validación de esquemas/claves #3 y un [núcleo de diff #4](ROW_DIFF.md), conectado a la [revisión visual #8](DIFF_REVIEW.md) para DuckDB plano. Este plan es orientativo; cada fase requiere validar la anterior.

1. **Validación técnica / PoC**: validar el hueco real y dependencias
2. **Configuración inicial**: crear base mínima verificable
3. **MVP incremental**: funcionalidad por issues pequeños
4. **Pruebas y estabilización**: pruebas, documentación y límites
5. **Primera versión pública**: release revisada y reproducible
6. **Ampliaciones**: funciones adicionales tras feedback

El roadmap existente termina en [v1.0.0](STABLE_RELEASE.md), con distribución portable Windows x64 y alcance de formatos explícito. No hay un compromiso de versiones posteriores automático.

## Primeras tareas

- Spike #1: lectura read-only y comparación eficiente comprobadas con límites documentados
- Base #2: aplicación mínima Avalonia con consulta read-only de metadatos DuckDB
- #3: comparación de esquemas y claves comprobada, incluido smoke manual
- #4: núcleo de diff paginado DuckDB con cancelación y snapshot local verificado
- #6: lectores Core de los cuatro formatos con límites explícitos
- #7: selección visual de formatos/tablas, tipos CSV confirmados y claves explícitas con bloqueo de ambigüedad
- #8: revisión paginada DuckDB, detalle, progreso y cancelación; otros formatos aún sin diff integrado
- #9: informe JSON local reproducible desde el snapshot validado, sin sobrescritura y con límites explícitos
- #10: CI Windows estándar gratuito, analizadores SDK y corpus sintético de regresión/read-only
- #11: distribución experimental v0.1.0 con MIT, avisos/revisión técnica de terceros, ZIP exacto y smoke en VM Windows 11 sin runtime adicional, cierre 0 e inventarios intactos. Publicación autorizada; continuación secuencial #12–#19 hasta v1.0.0, con pruebas y PR por issue

- #12: equivalencia de valores especiales verificada, BLOB acotado y representación UTC; rechazos explícitos de precisión/rango/anidados, sin ampliar formatos de diff. Preparación v0.2.0.

- #13: perfiles locales DuckDB con evidencia de contenido y reejecución explícita; carga sin abrir fuentes, privacidad y cambios/versiones rechazados o elegidos de forma visible.

- #14: filtros combinables y búsqueda literal acotada sobre el snapshot, resúmenes exactos y navegación bidireccional sin huecos; pruebas de un millón de filas y teclado.

- #15: rendimiento comparado con v0.1.0 en dos tamaños/tres repeticiones, matriz de cuatro lectores, candidato v0.2.0 y smoke del ZIP exacto en Windows 11; sin optimización especulativa.

- #16: contratos públicos, compatibilidad de informes/perfiles v0.x y deprecación explícita, con goldens históricos y política binaria alineada en el validador antiguo.

- #17: auditoría local read-only/rutas/SQL/CSV/fallos, configuración bloqueada y revisión básica Windows/teclado/UIA; límite explícito de archivos confiables, sin certificar aislamiento nativo ni DPI/lector de pantalla completos.

- #18: distribución portable y guía offline, verificador PowerShell 5.1 con ocho casos adversariales, candidato exacto probado en VM sin runtime adicional y entradas intactas. Checklist estable documentado en #19.

- #19: [candidato estable y checklist](STABLE_RELEASE.md), reutilizando el ZIP exacto validado, autorización existente y cierre mediante release/1.0.0 y sincronización. No se añade backlog posterior.

## Principio de alcance

No desarrollar simultáneamente los cuatro repositorios; comenzar por openapi-contract-lab y abrir los demás sólo cuando se decida.

## Etiquetas de fase

1. Validación: `phase:validation`.
2. Preparación: `phase:setup`.
3. MVP: `phase:mvp`.
4. Estabilización: `phase:quality`.
5. Versión pública: `phase:release`.
6. Mejoras posteriores: `phase:future`.
