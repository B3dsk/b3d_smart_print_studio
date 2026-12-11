> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio v1.3 – Native Infill Foundation

Táto verzia nadväzuje na v1.2, zachováva WPF UI, STL, profilové a Orca CLI moduly.

## Nové
- `B3DInfillPlanner.cs`: nezávislý geometrický scanline raster nad rezmi STL modelu; even-odd pravidlo pre viac polygonov a diery, voliteľné striedanie orientácie o 90°.
- `B3DProcessSettings`: vrstva, priemer trysky, rozstup čiar, počet stien a smer výplne; základné validácie.
- SelfTest: kontrola počtu rasterových čiar, dĺžky, striedania a chybného nastavenia.

## Obmedzenia / bezpečnosť
- Modul je **iba preview algoritmu**. Nerieši kompenzáciu šírky extrúzie, clipping výplne od perimetrov, cestovanie, retraction, pressure advance, top/bottom fill, supports ani firmware G-code.
- ManufacturingReady je false. Výrobný G-code z native enginu je stále blokovaný.
- Nepreberá kód externých slicerov. Externý Orca CLI zostáva samostatný voliteľný backend.
- Použitie na skutočnej tlačiarni až po dokončení validácie a fyzických testov.

## Spustenie
1. Otvorte `B3D.SmartPrint.sln` vo Visual Studiu na Windows.
2. Spustite `Build_Windows.bat`. Automatické testy zahŕňajú aj nový modul.
3. Testy sa spustia konzolovo, nový raster zatiaľ **nemá UI vizualizáciu**; jej integrácia je ďalší krok.

## Overenie
Bol overený obsah a integrita ZIP-u. Windows kompilácia, beh testov a reálna tlač nie sú v tomto prostredí dostupné.
