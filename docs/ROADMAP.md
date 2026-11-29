# Roadmap — data-diff-explorer

Hay un [PoC aislado del issue #1](DUCKDB_SPIKE.md) y una ventana básica del #2. El #3 aporta validación de esquema/claves pendiente de smoke manual; todavía no hay diff de filas. Este plan es orientativo; cada fase requiere validar la anterior.

1. **Validación técnica / PoC**: validar el hueco real y dependencias
2. **Configuración inicial**: crear base mínima verificable
3. **MVP incremental**: funcionalidad por issues pequeños
4. **Pruebas y estabilización**: pruebas, documentación y límites
5. **Primera versión pública**: release revisada y reproducible
6. **Ampliaciones**: funciones adicionales tras feedback

## Primeras tareas

- Spike #1: lectura read-only y comparación eficiente comprobadas con límites documentados
- Base #2: aplicación mínima Avalonia con consulta read-only de metadatos DuckDB
- #3: comparación de esquemas y claves implementada; integración pendiente de prueba visual manual
- Implementar diff de filas paginado y no destructivo

## Principio de alcance

No desarrollar simultáneamente los cuatro repositorios; comenzar por openapi-contract-lab y abrir los demás sólo cuando se decida.

## Etiquetas de fase

1. Validación: `phase:validation`.
2. Preparación: `phase:setup`.
3. MVP: `phase:mvp`.
4. Estabilización: `phase:quality`.
5. Versión pública: `phase:release`.
6. Mejoras posteriores: `phase:future`.
