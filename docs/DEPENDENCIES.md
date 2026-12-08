# Dependencias iniciales (#2)

Los packages.lock.json de cada proyecto son la lista exacta con versiones y hashes; restore de preparación usa `--locked-mode`. El propietario confirmó MIT para el código del repositorio el 06/12/2026; ver [LICENSE](../LICENSE). Las licencias de terceros se conservan por separado.

| Uso | Paquetes/versiones | Licencia |
| --- | --- | --- |
| Plataforma | SDK .NET 10.0.404 / runtime 10.0.15 | MIT con avisos de terceros del runtime |
| UI | Avalonia.Desktop, Themes.Fluent y paquetes Avalonia 12.2.0 | MIT |
| Compilación Avalonia | BuildServices 12.0.0 | MIT; assets excluidos explícitamente para no cargar la tarea opcional de telemetría |
| Motor | DuckDB.NET.Data.Full y Bindings.Full 1.5.6.1; DuckDB 1.5.6 | MIT |
| Transición Arrow del provider | Apache.Arrow y Scalars 23.0.0 | Apache-2.0 |
| Renderizado | SkiaSharp 3.119.4 y HarfBuzzSharp 8.3.1.3, incluidos paquetes NativeAssets | Wrappers MIT; conservar avisos de Skia/HarfBuzz nativos y terceros |
| Nativas Windows | Avalonia.Angle.Windows.Natives 2.1.27548.20260419 | Aviso BSD de 3 cláusulas incluido en el paquete |
| Interop y Linux (transitivos) | MicroCom.Runtime 0.11.7; Tmds.DBus.Protocol 0.94.1 | MIT |
| Tests | MSTest.TestFramework/TestAdapter/Analyzers 4.5.3; Microsoft.NET.Test.Sdk/TestHost/CodeCoverage 18.12.0; Microsoft.Testing.Platform y extensiones 2.5.3 | MIT; solo desarrollo, no servicios de pago |

El resto de paquetes Avalonia transitivos está fijado en sus lockfiles. Las licencias se examinaron en los nuspec y archivos de los paquetes restaurados desde NuGet público. La compatibilidad Windows 11 se comprobó con build, tests, publicación y apertura real. Paquetes de otras plataformas son transitivos; no implican soporte probado en ellas.

CI #10 usa únicamente `actions/checkout` v6, fijado al commit `d23441a48e516b6c34aea4fa41551a30e30af803`, [MIT](https://github.com/actions/checkout/blob/d23441a48e516b6c34aea4fa41551a30e30af803/LICENSE). Es una herramienta del runner, no dependencia distribuida con la aplicación. La imagen `windows-2025` estándar se mantiene por GitHub; su revisión exacta aparece en cada ejecución y no se presenta como imagen bit a bit fija. No se añaden paquetes de análisis, servicios comerciales, cachés ni uploads de artefactos.

Preparación #11: el paquete local conserva las licencias/avisos suministrados en los NuGet de las bibliotecas y el runtime. `scripts/candidate-notices.json` fija 48 textos oficiales suplementarios por commit y SHA256: Avalonia (incluido NOTICE), MicroCom, Tmds, licencias del árbol fuente DuckDB 1.5.6 y sqlite_scanner 5274128. Los commits de Avalonia/MicroCom/Tmds se contrastaron con sus nuspec. Los textos corresponden a terceros y no se relicencian bajo la MIT del proyecto; se guardan bajo `third-party/` dentro del candidato. La revisión técnica de atribuciones está documentada en [avisos de terceros](THIRD_PARTY_NOTICES.md), con versiones/digests de 23 paquetes y hashes de 5 nativas en scripts/candidate-license-review.json. Se añadió el NOTICE de Arrow y avisos de ANGLE; se excluyó TPC-H tras comprobar NOT_INSTALLED en la DLL real. El empaquetador rechaza dependencias/nativas que cambien sin revisar. El inventario conserva textos opcionales de forma conservadora; no es una opinión legal ni SBOM de enlace.

La preparación local necesita Internet para SDK/NuGet y, desde #6, la extensión SQLite 5274128 para DuckDB 1.5.6/windows_amd64 (MIT; SQLite dominio público). ReaderSetup la instala únicamente en `.tools/reader-extensions` y verifica el SHA256 fijado en SqliteExtension.cs; la copia al build/publish no requiere red. El runtime rechaza ausencia/hash distinto y nunca instala extensiones. Parquet/ICU siguen incorporados. No incluye telemetría de aplicación. Los scripts desactivan la telemetría del SDK/test runner mediante variables del proceso y excluyen la tarea opcional Avalonia.BuildServices. No se usan cuentas Avalonia, claves, tarjetas o complementos comerciales. Coste adicional obligatorio 0 €.

La distribución experimental #11 conserva los avisos de runtime .NET y los textos íntegros suministrados/suplementarios descritos arriba. El ZIP final con MIT y revisión técnica fue verificado en una VM Windows 11; ver [evidencia y límites](EXPERIMENTAL_CANDIDATE.md). Cambiar versiones o nativas exige repetir la revisión, sin heredarla silenciosamente.

Fuentes oficiales: [Avalonia 12.2.0](https://github.com/AvaloniaUI/Avalonia/releases/tag/12.2.0), [targets .NET](https://github.com/AvaloniaUI/Avalonia/blob/12.2.0/build/TargetFrameworks.props), [framework gratuito](https://docs.avaloniaui.net/tools/faq), [MSTest](https://github.com/microsoft/testfx), [test platform](https://github.com/microsoft/vstest). DuckDB y sus licencias se detallan en [el spike](DUCKDB_SPIKE.md).

## Seguimiento de SQLite

La [revisión de mantenimiento del 08/12/2026](SQLITE_MAINTENANCE.md) separa la versión declarada por fuente de la comprobación de runtime y concreta el camino de actualización compatible. No se han cambiado los binarios publicados ni se afirma una vulnerabilidad explotable demostrada.
