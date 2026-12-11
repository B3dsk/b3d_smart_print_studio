> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio v1.2 – nezávislé jadro

## Nové
- `Modules/NativeSlicer/B3DContourPlanner.cs`: samostatne vyvinutý algoritmus plánovania uzavretých 2D obrysových dráh zo skutočných rezov `B3DSliceEngine`.
- Každá dráha obsahuje vrstvu, výšku Z, súradnice XY a dĺžku v mm.
- Nové regresné testy overujú 10 obrysov kocky, ich celkovú dĺžku, uzavretosť a zákaz výrobného exportu.
- Existujúci Orca CLI bridge zostáva voliteľným backendom pre reálny slicing.

## Obmedzenia
Toto ešte NIE JE výrobný slicer. Neimplementuje kompenzáciu šírky extrúzie, perimetrové offsety, výplne, podpery, presuny, retrakciu, G-kód a validáciu firmware. `ManufacturingReady=false` je zámerné. Modul zatiaľ nie je napojený na GUI.

## Licencie
Nový algoritmus bol napísaný nezávisle bez kopírovania kódu Orca/Slic3r/Prusa. Externé backendy musia zostať licenčne vyhodnotené samostatne.

## Testovanie
Spusti `Build_Windows.bat` na Windows. Tento balík nebol zostavený v Windows/.NET prostredí; overená je štruktúra zdrojov a ZIP, nie runtime funkčnosť.
