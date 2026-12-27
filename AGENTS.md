# ARTO Sheets development rules

- Native Windows, WinUI 3, offline first, no account.
- `src/Arto.Sheets.Core` holds sheets, title blocks, the project file and PDF output and has no UI. `src/Arto.Sheets` is the window.
- `draft/` is the ARTO-Draft repository. Change shared code there, commit and push it, then update the pointer here.
- Light theme only, Carbon colours, Noto Sans, the same shell and compact sizes as ARTO Draft.
- Keep user drawings and client data out of tests and commits.
- Claim a feature works only when it has been run. Update `docs/` with the change.
