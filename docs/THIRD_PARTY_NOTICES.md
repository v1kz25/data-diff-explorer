# Third-party notices — Windows x64 distribution

The project's code is MIT, Copyright (c) 2026 Pablo Viqueira; see LICENSE. Dependencies retain their original terms. Full upstream texts are shipped under `third-party/`; this document does not replace them.

## Included components and obligations

| Component | Terms and distribution material |
| --- | --- |
| .NET runtime 10.0.15 | MIT plus Microsoft's complete supplied THIRD-PARTY-NOTICES.TXT; runtime package identity and NuGet digest are pinned |
| Avalonia 12.2.0, MicroCom 0.11.7, Tmds 0.94.1 | MIT; original copyright/permission text and Avalonia NOTICE are included from nuspec-matched commits |
| Apache Arrow/Scalars 23.0.0 | Apache-2.0 LICENSE plus NOTICE from the exact nuspec commit, located in the official split arrow-dotnet repository |
| SkiaSharp 3.119.4 / HarfBuzzSharp 8.3.1.3 | MIT wrappers plus the complete native THIRD-PARTY-NOTICES supplied by Microsoft, including BSD/MIT/Apache/zlib/font notices |
| Avalonia ANGLE 2.1.27548.20260419 | BSD-3-Clause root license plus pinned supplemental notices for xxHash, ceval, overlay, StackWalker, Abseil, zlib, ASTC encoder, RapidJSON and Khronos platform headers |
| DuckDB.NET 1.5.6.1 / DuckDB 1.5.6 | MIT wrapper/engine plus licenses of the bundled engine's third-party sources and ICU; source id and native SHA256 were checked against the actual DLL |
| sqlite_scanner 5274128 | MIT extension; embedded SQLite source is dedicated to the public domain. The pinned sqlite3.h identifies source version 3.38.1 and reproduces the dedication |

This product includes software developed at The Apache Software Foundation (https://www.apache.org/). This product includes software developed by the FreeType Project (https://freetype.org/); the FreeType License (FTL) option reproduced in the supplied notices is selected where applicable. Other bundled font notices remain intact. No endorsement by upstream authors is claimed. No upstream source is modified or relicensed by this distribution.

MIT/BSD notices and disclaimers are retained. Apache-2.0 copies and supplied NOTICE files are retained. zlib origin is acknowledged. The complete supplied notices retain any additional attribution/alternative-license text. Development tools, SDK, tests, VirtualBox and the Windows evaluation image are not distributed in the application ZIP.

## Scope and evidence of the review

Technical notice review dated 2026-12-06. `third-party/review.json` records all 23 dependency/runtime package versions and their NuGet SHA512 digests, plus SHA256 of DuckDB, SQLite extension, ANGLE, Skia and HarfBuzz. Packaging rejects changes to that reviewed set/content. Microsoft's runtime/native notices cover their supplied assets. Supplemental texts are fetched only during preparation, pinned by upstream commit and decoded-file SHA256; the two Gitiles responses are decoded from base64 before verification. Execution does not download notices or extensions.

The DuckDB DLL SHA256 is `7E90BDEF028D57B45490D6F53530E3C012A5D9ABDC4C6723449200663DC84ED0`. In-memory queries `SELECT library_version, source_id FROM pragma_version()` and `duckdb_extensions()` returned `v1.5.6` / `069cc9f9b5` and statically linked `autocomplete`, `core_functions`, `icu`, `json`, `parquet`. Installation/autoload were disabled and enumeration used an empty private extension directory, not the user's cache. TPC-H/TPC-DS were `NOT_INSTALLED`: their benchmark generators are not shipped; the unrelated TPC-H notice from the earlier conservative inventory was removed. No TPC benchmark claim is made.

ANGLE's nuspec points to `1c89805903c1482166356d3b950d474973180e61`. Its build workflow selects Windows D3D11 and disables Vulkan, OpenGL, D3D9, Metal, WebGPU and SwiftShader. Supplemental licenses also cover optional components conservatively; they are not a claim that every optional library was linked. RapidJSON's own notice identifies `bin/jsonchecker/` as the only JSON-license code; that test executable/source is not part of this payload. Its MIT headers and applicable dependency notices remain separate from that excluded test code.

This is a review of the pinned distribution's license/notice obligations, not a legal opinion, proof of binary reproducibility or link-level SBOM. The package does not advertise MIT as the license of every embedded component. The review does not certify vulnerability freedom; SQLite/native version maintenance and hostile-file handling remain part of the project's security work.

## Upstream provenance

- [Avalonia source and NOTICE](https://github.com/AvaloniaUI/Avalonia/tree/5d9e6d1b0e87337f74f233bead580db186412357)
- [Apache Arrow .NET NOTICE, nuspec commit](https://github.com/apache/arrow-dotnet/blob/79e3844aca811abb3f9c463c0c27d407723e13be/NOTICE.txt)
- [ANGLE build configuration](https://github.com/AvaloniaUI/angle/blob/1c89805903c1482166356d3b950d474973180e61/.github/workflows/build.yml), [dependency revisions](https://github.com/AvaloniaUI/angle/blob/1c89805903c1482166356d3b950d474973180e61/DEPS)
- [DuckDB source/license tree](https://github.com/duckdb/duckdb/tree/069cc9f9b5be802405797faecc284961b07c70ef)
- [SQLite extension source](https://github.com/duckdb/sqlite_scanner/tree/5274128259f73166c1f37f01190a4601f84c5525), [SQLite dedication/version header](https://github.com/duckdb/sqlite_scanner/blob/5274128259f73166c1f37f01190a4601f84c5525/src/sqlite/sqlite3.h)

Individual supplemental URLs/hashes are in `third-party/supplemental-sources.json`. Original nuspec, license/NOTICE and NuGet SHA512 files are preserved alongside each package. New dependency versions or native hashes require a fresh review rather than silently inheriting this result.
