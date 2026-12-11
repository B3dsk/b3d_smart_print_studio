> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio v1.6.1 DEV – Build Fix

- Opravená chyba CS0136 v `B3D.SmartPrint.SelfTest/Program.cs`.
- Lokálna premenná `args` bola premenovaná na `orcaArgs`, aby nekolidovala s implicitným `args` top-level programu.
- Odstránený duplicitný `using B3D.SmartPrint.Core;` v `UI/MainWindow.xaml.cs`.
- Funkčný rozsah v1.6 zostáva nezmenený; ide o build/test opravu.
