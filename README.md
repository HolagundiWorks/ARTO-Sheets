# ARTO Sheets

A native Windows app that puts ARTO Draft drawings on sheets: sheet sets, title blocks, notes, revisions and PDF issues.
ARTO views the drawing tree and sends the issued drawings with its transmittals.

See [docs/sheets.md](docs/sheets.md).

## Get the code

The drawing engine and a few window parts are shared with [ARTO Draft](https://github.com/HolagundiWorks/ARTO-Draft),
which is linked here as the `draft` submodule.

```powershell
git clone --recurse-submodules https://github.com/HolagundiWorks/ARTO-Sheets.git
```

## Build and run

Needs Windows 10 or 11 and the .NET 10 SDK.

```powershell
dotnet build ArtoSheets.slnx
```

```powershell
dotnet test ArtoSheets.slnx
```

To use a newer ARTO Draft engine, update the submodule, build, test and commit the new pointer.

```powershell
git submodule update --remote draft
```

Developed by Holagundi Works · [office@hcworks.in](mailto:office@hcworks.in) · Made in Hosapete 🇮🇳

## Licence

Apache 2.0; see [LICENSE](LICENSE), [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
