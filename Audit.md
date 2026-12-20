# Version 2.0 changes

The index now uses per-entry scan generations instead of a second set of file paths. Search stores the filename offset, supports optional bit-parallel one-edit matching and partitions exact and approximate hits. Design preview extraction is bounded and uses embedded previews or installed providers. Tests include synthetic container structures, not a native design application compatibility suite. See Guide.txt for cache, OCR and update limits.

---

# OMEGA SEARCH 1.1 review

## Changes

| Finding | Change |
|---|---|
| Each added character repeated a full filename search. | Narrow a completed result set when the query extends the prior term, filters and index are unchanged, and the result set is under one third of the library. Document searches still consult SQLite. |
| Folder changes could rescan unrelated drives. | Group directory updates by affected location. Use Windows change notifications for live updates, refresh on watcher failure and reconcile periodically. Use Rescan after unexpected changes. |
| Indexing repeatedly built SQL commands and committed each document separately. | Reuse the file insert command, group extracted text writes, and throttle progress counts. |
| Broad searches could allocate new folder prefixes per file. | Check paths using case-insensitive comparison and a directory boundary without concatenation. |
| The preview loaded entire image files. | Request Windows thumbnails and scaled PDF first pages. Recycle grid cells, cancel obsolete requests, cap concurrent requests at three and cache up to 256 icons and thumbnails. |
| Invalid size ranges could leave old results visible. | Clear stale results and explain the filter error. |

## Checks and limits

The release was cross-compiled for Windows x64. Linux tests cover search and filter logic, synthetic paths, SQLite full text matching, index insertion and sample documents. They do not exercise the Windows shell, WPF presentation, service access or USB hotplug. The timing shown in the app excludes typing delay and rendering.

Windows checks still required include installation over 1.0, keyboard and screen reader access, scaling at 100–200%, both themes, scrolling through large photo folders, missing codecs, disconnection during preview, service recovery and the location checks in README.md. Verify startup time and idle CPU on the target machine.

The local text index is unencrypted and may retain deleted data in database pages. File notifications may be delayed or missed. An unavailable preview falls back to a type icon. No claim of a security certification or Windows performance guarantee is made.

## Final synthetic test run

One million generated filenames gave 273 ms for the initial query and 43 ms on repeat. Selecting the 500,000 image records took 65 ms. Extending the query on 11 prior matches took 0.030 ms for the matching step. Timings vary with host load. The tests passed for incremental equivalence, cancellation, invalid ranges, multiple extensions, drive and folder boundaries, SQLite inserts, FTS5 and DOCX, XLSX and PDF sample text extraction.
