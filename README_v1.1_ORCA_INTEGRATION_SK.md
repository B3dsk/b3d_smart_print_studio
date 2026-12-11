> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio v1.1 – Orca CLI bridge (vývojové zdroje)

## Čo je implementované
- Nová karta „Slicer • Orca backend“ v natívnom WPF GUI.
- Výber existujúceho samostatne nainštalovaného OrcaSlicer EXE, STL/3MF modelu a strojového/procesného/filamentového JSON profilu.
- Reálne volanie CLI cez ProcessStartInfo.ArgumentList (bez shellu), asynchrónny výpis logu, Stop/Cancel a exit status.
- Kontrola vstupných súborov, nových nenulových `.gcode` a `.gcode.3mf` súborov vo výstupnom priečinku.
- Otvorenie vzniknutého textového `.gcode` v existujúcom B3D G-code Studiu na následnú kontrolu.
- Jednoduché self-testy na zostavenie argumentov a odmietnutie neexistujúceho EXE.

## Čo NIE JE hotové
- OrcaSlicer nie je súčasťou ZIP; jeho runtime treba samostatne stiahnuť z oficiálneho zdroja.
- Nie sú pribalené profily; používateľ zvolí skutočné JSON profily kompatibilné s nainštalovanou verziou OrcaSlicer.
- Neprebieha automatické vyhodnocovanie dedenia JSON profilov ani kontrola vzájomnej kompatibility; tá je ponechaná na OrcaSlicer CLI.
- `.gcode.3mf` vie bridge identifikovať, ale B3D ešte nemá parser ani tlačovú integráciu tohto balíka.
- Vrstevný 3D náhľad toolpath nie je v tejto verzii dopracovaný; pôvodný G-code Viewer ukazuje XY projekciu a nemusí chápať všetky vendor-specific G-code príkazy.
- Toto NIE JE certifikovaný export alebo bezpečnostná validácia tlačiarne. Bez testu konkrétneho profilu neposielať na zariadenie.
- V kontajneri nie je Windows / dotnet SDK; kompilácia a end-to-end slicing neboli vykonané.

## Použitie
1. Nainštalovať OrcaSlicer samostatne z https://github.com/OrcaSlicer/OrcaSlicer/releases.
2. Spustiť Build_Windows.bat a B3D.SmartPrint vo Visual Studiu.
3. Otvoriť kartu „Slicer • Orca backend“ a vybrať `.exe`, model, machine/process/filament JSON a EXISTUJÚCI výstupný priečinok (ideálne prázdny).
4. Stlačiť Slicovať, sledovať log a návratový kód.
5. Keď vznikne nový textový G-code, otvoriť ho do B3D a vykonať kontrolu. Pre Bambu môže byť potrebný formát `.gcode.3mf`, ktorý B3D zatiaľ neodosiela.

## Licencie
- B3D tu volá externý OrcaSlicer ako oddelený proces; nepreberá jeho C++ kód, binárky ani profily.
- OrcaSlicer je AGPL-3.0, pozri https://github.com/OrcaSlicer/OrcaSlicer. Pred spoločnou distribúciou alebo komerčným balením treba vykonať právne posúdenie odvodenej/kombinovanej povahy výsledku.
- Bambu networking plugin používa nevoľné knižnice a nie je zahrnutý.
- Je dôležité zachovať atribúcie a licencie akýchkoľvek externe pridaných profilov alebo komponentov.

CLI referencia: https://github.com/OrcaSlicer/OrcaSlicer/wiki/cli_mode
