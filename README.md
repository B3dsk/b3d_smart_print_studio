# B3D SmartPrint Studio • vo vývoji

**VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Windows aplikácia pre prípravu FDM tlače. Funkčnosť celej aplikácie na fyzických tlačiarňach zostáva neoverená.

## Spustenie na Windows

Spusť `SPUSTI_B3D_DEV.cmd`. Spúšťač vyberie úspešne zostavený DEV balík z GitHub Actions, skontroluje SHA-256 a otvorí aplikáciu. Na prvé stiahnutie potrebuje GitHub CLI prihlásené do účtu s prístupom k repozitáru. Pri nedostupnom GitHube vie použiť už spustenú lokálnu verziu.

## Tlač s profilom výrobcu

1. V Model Studiu otvor STL. Pre veľkú sieť môžeš posuvníkom nastaviť redukciu a po výpočte skontrolovať skutočný počet trojuholníkov.
2. V **Tlačiarne • Profily** vyhľadaj názov stroja a trysku. Skontroluj proces a filament, potom zvoľ **Priradiť zdrojové JSON profily Orca**. Windows distribúcia obsahuje JSON katalóg OrcaSlicer 2.5.4. Pri zostavení zo zdrojov môžeš aj importovať celý priečinok `resources/profiles` so zdrojovými JSON súbormi.
3. Na karte **Slicer • Orca backend** vyber nainštalovaný OrcaSlicer **2.5.4**, výstupný priečinok a aktuálny model alebo STL/3MF súbor. B3D posiela OrcaSliceru pôvodné cesty k profilom, aby načítal rodičovské nastavenia aj šablóny štartovacieho a ukončovacieho G-kódu.
4. Výstup každého behu sa uloží do samostatného priečinka. Tlačidlo **Prehrať export po vrstvách v OrcaSliceri** otvorí výsledný `.gcode.3mf` vo vybranom OrcaSliceri. Textové dráhy môžeš načítať aj v G-code Studiu a prechádzať posuvníkom po pohyboch G0/G1. Úplný náhľad vrátane oblúkov použije Orca.

Softvérová skúška s OrcaSlicerom 2.5.4 používa uzavretý diel s priechodným otvorom. Overuje naslicovanie, extrúzie, identitu stroja a zhodu G-kódu podložky v balíku s textovým exportom. Overené kombinácie (0,4 mm tryska, predvolený proces a filament): Bambu Lab P1S, H2S, Prusa CORE One, Creality Ender-3 V3 KE, Qidi X-Plus 3 a Voron 2.4 350. Skúška prebehla cez B3D CLI bridge s Linux verziou Orca 2.5.4. Katalóg načítal 1 201 konfigurácií strojov a trysiek. Prítomnosť profilu v katalógu sama nepotvrdzuje naslicovanie ani fyzickú tlač.

## Porovnanie polohy a nonplanárny režim

Model Studio porovná šesť základných polôh podľa geometrickej plochy previsov a kontaktu s podložkou. Pomocou Shift + klik označíš rovinu, ktorej previs chceš obmedziť. Výber zahŕňa rovnako orientované koplanárne trojuholníky. Výsledky sú v mm². Hmotnosť skutočných podpier a ich vyberateľnosť vyžadujú ďalšie overenie.

Karta **Nonplanar • redukcia podpier** zdieľa aktuálny model s Model Studiom. Obsahuje experimentálny výpočet zakrivených dráh, kontrolu obálky hlavy a prehrávač pohybov. Samostatný nonplanárny export má vlastné obmedzenia pre generický Marlin a referenčné podložky Bambu P1S/H2S. Rozsah bežných profilov Orca sa na tento export neprenáša.

## Zostavenie

`Build_Windows.bat` zostaví riešenie a spustí regresné kontroly. `Publish_Windows_EXE.bat` vytvorí samostatný Windows x64 balík. SDK určuje `global.json`. Projekt zahŕňa lokálny balík Clipper2 2.0.0 a konfiguráciu obnovy NuGet. Súbor [STAV_PROJEKTU.md](STAV_PROJEKTU.md) vysvetľuje označenie DEV.
