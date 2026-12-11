> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio NATIVE v0.6 — Visual Studio

C# / .NET 8 / WPF. Zdrojovy projekt pre Visual Studio 2022. Program nevyzaduje Python.

## Organizacia
- `B3D.SmartPrint/UI` — WPF XAML, code-behind
- `B3D.SmartPrint/Modules/Geometry` — STL parser a transformacie
- `B3D.SmartPrint/Modules/GCode` — G-code simulacia a upravy
- `B3D.SmartPrint/Core/Localization` — JSON lokalizacia so SK/EN prelozenymi zakladnymi ovladacmi
- `B3D.SmartPrint/Core/Storage` — prehladne zapisovatelne cesty v LocalAppData
- `B3D.SmartPrint/Resources/Languages` — jazykove JSON; anglictina je len ciastocne lokalizovana
- `B3D.SmartPrint/Resources/Profiles` — rezervovane pre overene profily strojov
- `B3D.SmartPrint/External/{Managed,Native,Licenses}` — miesto na schvalene kniznice; zatial bez externych DLL
- `B3D.SmartPrint/Config` — dokumentacia konfigurovania
- `B3D.SmartPrint/runtime` — sablona, realne logy/reports/cache sa nemaju zapisovat vedla EXE
- `B3D.SmartPrint.SelfTest` — testy G-code a STL

## Spustenie
Otvor `B3D.SmartPrint.sln` vo Visual Studio 2022 s workloadom .NET desktop development a .NET 8 SDK. `Build_Windows.bat`, `Test_Windows.bat`, `Publish_Windows_EXE.bat`.

## Stav
Roztriedenie je vykonane na zdrojovej urovni. Jazykovy prepinac preklada zakladne ovladace SK/EN, **nie uplne cele rozhranie**. Build na Windows ani testy C# neboli vykonane v tomto Linux prostredi (chyba dotnet SDK). STL, G-code a ich obmedzenia ostavaju podla v0.5. Ziadny slicing engine ani univerzalny export priemyselnych tlaciarni nie je implementovany. Ziadna DLL nie je presuvana po vydani: .NET runtime zavislosti musia zostat v strukture urcenej publikacnym procesom.

## v0.6.2 – oprava vyberu SDK
- `global.json` vybera stabilne SDK 9.0.100 s `latestFeature`, teda na PC s SDK 9.0.318 pouzije SDK 9.0.318.
- Projekt sa stale kompiluje pre `net8.0-windows`; na spustenie je potrebny .NET 8 Desktop Runtime alebo self-contained publish.
- Netestovane zostavenie na realnom Windows: `Build_Windows.bat` je potrebne spustit, az potom potvrdit vysledok.
- Ak je v nadradenom priecinku `global.json` s verziou 8.0.100, subor v tomto baliku ma prednost len pokial spustas build v priecinku tohto projektu.

## v0.6.3 – oprava NETSDK1004
SelfTest je teraz súčasťou `.sln`. Skript vykoná restore celého riešenia, build oboch projektov a následne reálne spustí testy. Pozri CHANGELOG_v0.6.3_SK.md.
