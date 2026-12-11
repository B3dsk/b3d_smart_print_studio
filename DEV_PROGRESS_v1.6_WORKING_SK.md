> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio – priebežný zdrojový stav v1.6

**Dátum:** 24. október 2026. **Nie je to release, nie je to ZIP ani potvrdený Windows build.**

## Čo je skutočne v zdrojovom kóde

- Zlúčený zdroj v1.3 s rozpracovaným profilovým modulom v1.5. Profilový modul má vlastnú kartu na import a editáciu lokálnych profílov Orca/Bambu JSON a základných Prusa vendor INI.
- Vývojový B3DLayerPathPlanner: geometrické odsadenie prvej a vnútorných stien; jednoduchý rectilinear infill s plnými spodnými/vrchnými vrstvami a riedkou vnútornou výplňou.
- Prísne obmedzenia: **jediný konvexný uzavretý 2D obrys na vrstve**. Otvory, viac ostrovov, otvorené kontúry a konkávne útvary sa preskočia s upozornením. Pri príliš veľkom odsadení sa cesta nevygeneruje. Toto nie je hotový profesionálny polygonový engine.
- B3DNativePreviewWindow: viditeľný náhľad skutočne vypočítaných 2D dráh s prepínaním vrstiev a legendou typov ciest.
- Model Studio: editovateľné nastavenia výšky vrstvy, šírky dráhy, počtu stien a výplní. Profile Manager vie preniesť podporované absolútne hodnoty zo zvoleného profilu do náhľadu.
- Pripravené samostatné C# regresné scenáre s jednoduchým kubickým modelom, konvexnou geometriou, stropnými a spodnými vrstvami, kolapsom dráhy, odmietnutím nevhodnej geometrie, cancellation token a profilovým dedičstvom.
- Výrobný export z vlastného enginu je naďalej zámerne vypnutý. Externý Orca backend zostal samostatným voliteľným adaptérom.

## Overenie v tomto prostredí

- Parsovanie App.xaml, MainWindow.xaml a oboch .csproj prešlo.
- Všetky XAML event handlery majú zodpovedajúce metódy a všetky uvádzané Compile Include cesty selftestu existujú.
- **C# kompilácia a skutočné vykonanie testov nie sú overené**: nie je nainštalovaný .NET SDK ani WPF runtime.
- Žiadne profilové súbory, licencované knižnice ani binárky tretích strán nie sú pribalené.

## Nasledujúca práca

1. Windows kompilácia/testy; oprava chýb, ak sa vyskytnú.
2. Robustná polygonová geometria pre konkávne obrysy, viac ostrovov a otvory s overenými offsetmi.
3. Extrúzia, pohybové dráhy, retrakcie, limit objemového prietoku, výstupné G-code dialekty a simulácia — iba po geometrickej validácii.
4. Profily reálnych tlačiarní so správnou interpretáciou podmienok, trysiek, materiálov, firmvéru a limitov.
5. Lepší 3D viewport, supporty, modulátory, kalibrácie, zrušenie prepočtu, progress indikátor.

**Žiadne aktualizované percento dokončenia nie je odvoditeľné bez Windows testov.**
