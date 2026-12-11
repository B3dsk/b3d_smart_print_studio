> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio v1.6 DEV

Vývojová zdrojová verzia. **Nie je potvrdený Windows build ani výrobný slicer.**

## Hlavné zmeny oproti v1.3
- B3D Native Layer Path Planner: odsadené vonkajšie/vnútorné steny pre jednoduché konvexné uzavreté obrysy.
- Plné spodné/vrchné vrstvy a riedka lineárna výplň s alternovaným smerom.
- Samostatné okno Layer Path Preview s prepínaním vrstiev.
- Profile Manager pre lokálny import Orca/Bambu JSON profilov a základný import Prusa vendor INI.
- Dedenie profilov, základná kompatibilita stroj/filament/proces, lokálne používateľské override súbory.
- Prenos vybraných podporovaných parametrov procesu do experimentálneho B3D Native Preview.
- Rozšírené self-test zdroje pre geometriu, profily a chybové stavy.

## Zámerné obmedzenia
Vlastný slicer zatiaľ odmieta konkávne kontúry, otvory, viac ostrovov a otvorené reťazce. Negeneruje výrobný G-code. Extrúzia, retrakcie, travels, supporty, volumetric flow a firmware dialekty ešte nie sú výrobným spôsobom implementované.

## Čo bolo staticky overené
- `App.xaml`, `MainWindow.xaml` a projektové XML sa dajú parsovať.
- XAML event handlery majú implementované metódy.
- Patch v1.6 sa aplikoval na v1.3 bez konfliktov.
- ZIP archív bol po vytvorení skontrolovaný na poškodenie.

## Čo treba overiť na Windows
1. Spusti `Build_Windows.bat`.
2. Ak build prejde, spusti self-testy cez `Test_Windows.bat`.
3. Spusti aplikáciu cez Visual Studio a otestuj Model Studio, Native Preview a kartu Tlačiarne/Profily.
4. Pri prvej chybe pošli screenshot alebo celý text chyby; oprava sa bude robiť z tejto v1.6 vetvy.

## Licencie a cudzie profily
Balík neobsahuje databázy, binárky ani zdrojový kód OrcaSlicer/Bambu Studio/PrusaSlicer. Obsahuje iba importéry na lokálne používateľom dostupné profily. Pred budúcou redistribúciou cudzích profilov alebo backendov treba osobitne posúdiť licencie.
