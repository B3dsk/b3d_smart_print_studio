> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio – NATIVE v0.6.1

Opravené kompilátorové chyby podľa Windows build logu:
- `CS0103`: chýbajúci `System.IO` pre Path, File a Directory v úložisku a jazykovom katalógu.
- `CS0104`: konflikt `System.IO.Path` a WPF `System.Windows.Shapes.Path` v MainWindow.
- `CS0165`: neinicializovaná premenná `m` v parsovaní G-kódu.
- `global.json`: používa stabilnú rodinu .NET 8 SDK namiesto preview SDK.
- `Build_Windows.bat`: build a konzolový self-test po zostavení.

**Upozornenie:** v Linux prostredí nie je k dispozícii .NET SDK; skutočná Windows kompilácia nebola vykonaná. Žiadna z funkcií nie je certifikovaná na fyzickú výrobu.
