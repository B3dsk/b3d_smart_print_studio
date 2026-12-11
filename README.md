# B3D SmartPrint Studio — VO VÝVOJI

> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.


Vývojová Windows aplikácia pre prípravu 3D tlače, geometriu, profily, G-code a vlastný B3D slicer. Aktuálny stav je DEV, nie produkčne overený slicer.

## Spustenie bez kompilácie

Raz si ulož súbory z priečinka `tools/launcher` vedľa seba a spusti `Spustit_B3D.cmd`. Potrebný je Windows 10/11 x64, Windows PowerShell ; oficiálny prenosný GitHub CLI si spúšťač automaticky pripraví a overí pomocou pevne určeného SHA-256. Ručná inštalácia nie je potrebná. Pri prvom prístupe do súkromného repozitára sa prihlás účtom s oprávnením. Token nevkladaj do skriptu.

Spúšťač pri každom štarte zisťuje posledné publikované vydanie, stiahne hotový self-contained Windows balík iba ak chýba alebo nesedí SHA-256, overí archív a spustí EXE. Nepotrebuje Git, Visual Studio ani .NET SDK. Nepoužíva zdrojový checkout. Cache je v LocalAppData/B3D/SmartPrintLauncher. Samostatný offline režim: `Spustit_B3D.cmd -Offline`. Pri neúspešnej online kontrole sa stará verzia automaticky nespúšťa.

Pred prvým použitím musí existovať úspešne publikované vydanie. Workflow **B3D - publikovanie Windows vydania** sa spúšťa ručne; najprv vykoná build a SelfTest, až potom vytvorí release. Vývojová vetva develop sa nepublikuje po každom commite. SHA-256 kontroluje integritu, nenahrádza digitálny podpis.

## Vývoj

- `develop`: pracovná vetva, nové UI, STL/3MF, profily, Pilot a natívny náhľad.
- `main`: základná vetva; plná funkčnosť GUI zatiaľ nie je potvrdená.
- `Build_Windows.bat`: zostavenie a testy; `Test_Windows.bat`: samostatné testy.
- `Publish_Windows_EXE.bat`: lokálne publikovanie pre vývojára.
- Zdrojový vývoj vyžaduje .NET SDK 9, aplikácia cieli na .NET 8 WPF.

## Rozpracované moduly — bez potvrdenia funkčnosti

Geometry: STL, základný 3MF import a transformácie. STEP ešte nemá CAD kernel. NativeSlicer: vrstvy, steny a výplň jednoduchých konvexných obrysov; výrobný G-code je blokovaný. Profile Manager: import lokálnych profilov Orca/Bambu a základný Prusa INI. Orca CLI: samostatný externý backend. G-code Studio: čiastočná simulácia a postprocessing. Pilot: voliteľný AI poradca. Podpory a nesting sú zatiaľ analytické moduly.

Žiadne externé slicery ani ich profily nie sú pribalené. Táto verzia nie je určená na prípravu výrobnej tlače. Kompletný tlačový postup zatiaľ nie je potvrdený ako funkčný.

Aktuálne označenie a rozsah overenia: [STAV_PROJEKTU.md](STAV_PROJEKTU.md).
