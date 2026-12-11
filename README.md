# B3D SmartPrint Studio — VO VÝVOJI

> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.


**B3D SmartPrint Studio** is an experimental native Windows application for 3D-print preparation, model processing, printer/material profiles, G-code analysis and a gradually developed native B3D slicing engine.

> Development status: **v1.6.1 DEV**. This is not yet a production-certified slicer. Native production G-code output remains intentionally restricted while geometry and toolpath validation are under development.

## Quick start on Windows

The simplest development launch is:

```bat
START_B3D.bat
```

The launcher tries, in order:

1. `publish-win-x64/B3D.SmartPrint.exe`
2. an existing Release build
3. a local build using the installed .NET SDK

Launcher diagnostics are written to `runtime/logs/launcher.log`.

## Build and test

```bat
Build_Windows.bat
```

This restores the full solution, builds the WPF application and self-test project, and runs the self-tests.

Dedicated self-test:

```bat
Test_Windows.bat
```

Create a self-contained Windows x64 build:

```bat
Publish_Windows_EXE.bat
```

## Current architecture

- **B3D.SmartPrint** — WPF desktop application
- **Geometry** — STL import, transforms, mesh/slice analysis
- **NativeSlicer** — experimental contour, layer-path and infill planning
- **Profiles** — printer/material/process profile catalogue, validation and overrides
- **Slicing** — optional OrcaSlicer CLI bridge while the native engine is developed
- **GCode** — G-code analysis and experimental post-processing routines (not validated for printer use)
- **Supports / Nesting / Machine** — early-stage analytical modules
- **Pilot** — AI-assistant foundation
- **B3D.SmartPrint.SelfTest** — regression/self-test executable

## Intended development environment

- Windows 10/11 x64
- Visual Studio 2022 recommended
- .NET 9 SDK currently selected by `global.json`
- Application target: `net8.0-windows`

## Important safety status

This repository is under active development. Generated or modified machine code must be reviewed before use on real hardware. Experimental native slicing features are not yet considered production-ready.

## Licensing / third-party software

Third-party components and integrations must retain their original licenses. See `B3D.SmartPrint/External/Licenses/THIRD_PARTY_NOTICES.txt` and module documentation. OrcaSlicer integration is kept as an external CLI bridge rather than copied into the B3D source tree.

Aktuálne označenie a rozsah overenia: [STAV_PROJEKTU.md](STAV_PROJEKTU.md).
