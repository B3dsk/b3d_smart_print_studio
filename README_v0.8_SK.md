> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio – NATIVE v0.8 (vývojový zdrojový projekt)

Pripravené na Visual Studio 2022, .NET 8 WPF. Inštalátor sa nepridáva.

## Nové funkcie
- Split Bodies: rozdelenie STL podľa **presne zhodných súradníc vrcholov** na samostatné sieťové telá; export samostatných STL do nového priečinka. Nie je to CAD Boolean/Split by Plane.
- Mirror X/Y/Z: fyzická geometrická zmena modelu s opravou orientácie trojuholníkov.
- 3D pohľad: mriežka pracovnej podložky, Fit to Model, Top View a ukončenie mouse capture pri uvoľnení tlačidla.
- Pôvodný G-code editor, v0.7 Pilot a jazykové súbory zachované.

## Dôležité obmedzenia
- Bez integrovaného slicovacieho enginu, generovania podpôr, Boolean rezov a robustného priemyselného 3D nestingu. Tieto funkcie nemožno označiť za implementované.
- Mriežka je vizuálna a nie je validovaným profilom konkrétnej tlačiarne.
- Nový zdrojový kód tu nebol kompilovaný vo Windows; otestuj cez Build_Windows.bat a F5.
- Drag & drop, 3MF a STEP ešte nie sú zahrnuté v tomto builde; sú potrebné samostatné parsery.
