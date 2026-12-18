# B3D SmartPrint Studio • vo vývoji

**VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Windows aplikácia pre prípravu FDM tlače. Funkčnosť celej aplikácie na fyzických tlačiarňach zostáva neoverená.

## Spustenie na Windows

Spusť `SPUSTI_B3D_DEV.cmd`. Číslo DEV build X.Y (poradie GitHub workflow a pokus) je v hlavičke aplikácie aj názve vydania. Starší release spúšťač tiež načíta najnovšie vydanie z hlavnej vývojovej vetvy, bez zostavovania na PC. Spúšťač vyberie úspešne zostavený DEV balík z GitHub Actions, skontroluje SHA-256 a otvorí aplikáciu. Na prvé stiahnutie potrebuje GitHub CLI prihlásené do účtu s prístupom k repozitáru. Pri nedostupnom GitHube vie použiť už spustenú lokálnu verziu.

## Tlač s profilom výrobcu

1. V Model Studiu otvor STL. Pre veľkú sieť môžeš posuvníkom nastaviť redukciu a po výpočte skontrolovať skutočný počet trojuholníkov.
2. V **Tlačiarne • Profily** vyhľadaj názov stroja a trysku. Skontroluj proces a filament, potom zvoľ **Priradiť zdrojové JSON profily Orca**. Windows distribúcia obsahuje JSON katalóg OrcaSlicer 2.5.4. Pri zostavení zo zdrojov môžeš aj importovať celý priečinok `resources/profiles` so zdrojovými JSON súbormi.
3. Na karte **Slicer • Orca backend** vyber nainštalovaný OrcaSlicer **2.5.4**, výstupný priečinok a aktuálny model alebo STL/3MF súbor. B3D posiela OrcaSliceru pôvodné cesty k profilom, aby načítal rodičovské nastavenia aj šablóny štartovacieho a ukončovacieho G-kódu.
4. Výstup každého behu sa uloží do samostatného priečinka. Tlačidlo **Prehrať export po vrstvách v OrcaSliceri** otvorí výsledný `.gcode.3mf` vo vybranom OrcaSliceri. Textové dráhy môžeš načítať aj v G-code Studiu a prechádzať posuvníkom po pohyboch G0/G1. Úplný náhľad vrátane oblúkov použije Orca.

Softvérová skúška s OrcaSlicerom 2.5.4 používa uzavretý diel s priechodným otvorom. Overuje naslicovanie, extrúzie, identitu stroja a zhodu G-kódu podložky v balíku s textovým exportom. Overené kombinácie (0,4 mm tryska, predvolený proces a filament): Bambu Lab P1S, H2S, Prusa CORE One, Creality Ender-3 V3 KE, Qidi X-Plus 3 a Voron 2.4 350. Skúška prebehla cez B3D CLI bridge s Linux verziou Orca 2.5.4. Katalóg načítal 1 201 konfigurácií strojov a trysiek. Prítomnosť profilu v katalógu sama nepotvrdzuje naslicovanie ani fyzickú tlač.

## Pracovná plocha a import
STL sa pri importe vycentruje na podložke Z=0; 3MF zachováva umiestnenie tlačiteľných položiek z build sekcie. Import podporuje interné odkazy 3MF Production na ďalšie .model súbory vrátane vnorených komponentov a ich transformácií. Farby, nastavenia slicera a viacmateriálové priradenia sa neprenášajú.
V pracovnej ploche ľavé tlačidlo otáča kameru, pravé presúva celý aktuálny model v XY, stredné posúva kameru, koliesko približuje. Fit zobrazí model aj podložku, Diel priblíži len model. Rozmery podložky nastav v pravom paneli; sú zhodné s hranicami X/Y profilu pri nulovom dodatočnom posune exportu.

## Vlastné jadro B3D Slicer (DEV)

1. Otvor STL, polož model na Z=0 a vyber kartu **Pracovná plocha**.
2. Vyber **Rovinné vrstvy**, **Nonplanar • konformálne horné povrchy** alebo **Nonplanar • redukcia podpier**. Výpočet STL → rezy → kompenzované steny a výplň → 3D pohyby → G-code prebieha v B3D, s knižnicou Clipper2 na polygóny. Orca sa pri tomto výpočte nespúšťa.
3. Nastav a over údaje stroja, materiálu a rozmery hotendu. Stlač **NASLICOVAŤ**. Náhľad sa otvorí priamo v centrálnej pracovnej ploche a možno sa vrátiť do prípravy. Prehrávač má posuvník vrstiev a pohybov podľa skutočného G-code. Export je dostupný iba po prechode implementovanými kontrolami.
4. Vývojový export: generický 3-osový Marlin s ručne zadanými parametrami a podpora referenčnej podložky Bambu P1S/H2S. Plná výplň, jeden materiál, uzavretá sieť do 100 000 trojuholníkov (väčšie modely najprv zredukuj). Riedka výplň a nepodopreté dráhy blokujú export. Katalóg profilov Orca sa na natívny export automaticky neprenáša.

### B3D Support Access – uzavreté dutiny a orientácia

Model Studio porovná šesť základných polôh. Shift + klik označí koplanárny povrch a jeho previs dostane prioritu. Voliteľná analýza dutín vytvorí rezy po 0,5 mm a vzorkovanú mriežku XY (od 1 mm); spojitosť vzduchu určuje 3D flood-fill zo všetkých vonkajších hraníc. Označí oblasti previsov nad uzavretým vzduchom aj nad vzduchom spojeným s exteriérom. Poradie berie do úvahy kontakt s podložkou, chránenú plochu, riziko uzavretých dutín a celkový previs.

Natívne slicovanie počíta analýzu z rovinných rezov vstupného modelu pri zvolenej vrstve a mriežke XY od 0,5 mm; rozlíšenie sa automaticky zväčší pri veľkých modeloch, výsledok uvádza skutočný krok. Exportovaný JSON report obsahuje odhad uzavretého objemu dutín a rizikové plochy po vrstvách. Sú to vzorkované geometrické odhady, nie objem podpier ani dôkaz ich vyberateľnosti. Malé otvory môžu uniknúť rozlíšeniu. Automatické generovanie podpier, plánovanie ich vyberania a fyzické overenie tlače zostávajú vo vývoji.

## Zostavenie

`Build_Windows.bat` zostaví riešenie a spustí regresné kontroly. `Publish_Windows_EXE.bat` vytvorí samostatný Windows x64 balík. SDK určuje `global.json`. Projekt zahŕňa lokálny balík Clipper2 2.0.0 a konfiguráciu obnovy NuGet. Súbor [STAV_PROJEKTU.md](STAV_PROJEKTU.md) vysvetľuje označenie DEV.
