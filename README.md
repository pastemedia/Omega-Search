# OMEGA SEARCH 2.0

[Download the Windows x64 installer](https://github.com/pastemedia/Omega-Search/releases/tag/v2.0.0) · [User guide](Guide.txt)

Fast filename and document search across local and USB drives. Only Desktop and Downloads are included on C:. Use **Ctrl+Alt+F** to bring back search, **Ctrl+2** for adjustable design thumbnails and **Fuzzy** for one typo. Other features include optional offline Windows OCR, duplicate comparison, batch copying, favourites, history and opt-in GitHub updates.

The published installer is self-signed. Windows may show a warning. Check the SHA-256 on the release page. Locally built copies are unsigned unless both OMEGA_SIGN_CERT and OMEGA_SIGN_KEY are set to PEM file paths outside the repository and osslsigncode is available.

See Guide.txt for installation, search syntax, indexing scope and privacy.

## Build
Use .NET 10 SDK, Python 3 and NSIS 3 with dotnet and makensis on PATH.
From a clean source directory run `python build.py`. The installer is
written to shared/OmegaSearch-2.0-Setup.exe. The application is self-contained,
targets win-x64 and requires Windows 10 version 2004 or newer.
For just the binaries use `dotnet publish OmegaSearch -c Release -o omega-package`.

## Components
* Finder.cs and Main.xaml handle the WPF window, tray, previews and saved filters.
* Service.cs hosts a Windows service that reads directory IDs via
  FSCTL_ENUM_USN_DATA and the current USN via FSCTL_QUERY_USN_JOURNAL.
  No journal is created. Only local interactive clients are granted access.
* Index.cs runs in the user's tray process. It resolves IDs with OpenFileById,
  scans accessible files, maintains SQLite and publishes filename snapshots.
  FileSystemWatcher drives live updates. Journal rollback or an unavailable watcher can trigger a
  reconciliation scan. A full scan also runs every four hours. Directory traversal
  is the fallback for unsupported or unavailable volumes.
* Documents.cs extracts text and Search.cs combines FTS hits and filename filters.

## Verification
Run from Tests with `dotnet run -c Release -- fixtures/sample.pdf fixtures/sample.xlsx fixtures/sample.docx`.
The synthetic million-record tests exercise the shared search code.
The Linux test harness substitutes volume access and the Windows RTF control.
The three sample documents are included. Regeneration via fixtures.py
requires python-docx, openpyxl and reportlab.

## Windows acceptance checks still required
1. Install, start from Start, check service status with sc.exe query OmegaSearch.
2. Create a distinct test file on Desktop, Downloads and a local data disk.
   Verify that a fourth copy in C:\Temp is absent. Test a redirected Desktop.
3. Insert and remove a USB disk. Rename, edit and delete a file. Verify results
   after each operation, after restart and with the service stopped.
4. Check document matches, first-page previews, dark mode, sorting, saved
   filters, pause/resume, startup and Ctrl+Alt+F. Confirm access restrictions
   using two Windows users. Check idle CPU and startup with a populated cache.
5. Exit from the tray, uninstall, and verify service and shortcut removal.
