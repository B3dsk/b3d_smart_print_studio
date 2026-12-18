# B3D SmartPrint Studio – priority vývoja v1.7 DEV
18.12.2026 • Vývojový plán pre verziu DEV. Podporované funkcie a obmedzenia sú v [stave projektu](STAV_PROJEKTU.md).

## P0 – reprodukovateľný build a funkčný základ
- [ ] Inventarizovať existujúce moduly a testy; reprodukovať chyby importu, UI a exportu.
- [x] Windows CI: restore, build, self-test, publikovanie DEV artefaktu iba po úspechu testov.
- [ ] Stabilný spúšťač s aktualizáciou hotového balíka z GitHub Releases, kontrolou integrity, logom a návratom na predchádzajúci balík pri chybe; bez nutnosti lokálnej kompilácie.
- [ ] Import binárneho a ASCII STL, kontrola konečných súradníc, degenerovaných trojuholníkov, uzavretosti siete a jednotiek; explicitné hlásenie neplatnej geometrie.
- [ ] STEP/3MF: overiť existujúcu implementáciu, transformácie a jednotky; nepodporované dáta nezamlčať.
- [x] Základný workflow STL → profil → slicing → náhľad → validácia → export.
- [ ] Dočasný Orca CLI bridge: explicitný výber dostupného enginu, kontrola návratového kódu a výstupu, žiadne predstieranie natívneho slicovania.
- [ ] Natívne jadro: robustný prienik roviny so sieťou, spojenie segmentov do uzavretých kontúr, diery, ostrovy, offsety perimetrov, výplň, horné/spodné plochy.
- [x] Náhľad dráh podľa vrstvy a typu pohybu, posuvník vrstiev, odhad času a materiálu s označením odhadu.
- [ ] Výpočet extrúzie podľa geometrie dráhy, priemeru filamentu a profilu; režimy E, retrakcie, travel a limity rýchlosti.
- [ ] Validátor G-code: jednotky, absolútne/relatívne režimy, hranice pracovného priestoru, teplotné a rýchlostné limity, neplatné čísla, neznáme príkazy podľa profilu. Blokovať export pri kritickej chybe; neoverený natívny výstup len na analýzu.
- [ ] Testovacie modely: kocka 20 mm, dutý valec, dva ostrovy, tenká stena, previs, poškodená sieť. Overiť kontúry, diery, počet vrstiev, extrúziu, deterministický výstup a odmietnutie chybných vstupov.

## P1 – použiteľný FDM slicer
- [ ] Podpory a rozhranie podpôr, mosty, švy, adaptívne vrstvy, viac objektov.
- [ ] Profily: najprv Bambu P1S/H2S, následne Prusa, Creality, Qidi, Elegoo, Anycubic, Raise3D, UltiMaker, Voron a vlastné stroje. Rozlišovať Marlin/Klipper/Bambu a nepoužívať univerzálny štartovací G-code bez validácie.
- [ ] Materiály PLA, PETG, ASA, ABS, TPU, PA, PC a kompozity; limity podľa konkrétneho materiálu, hotendu a stroja.
- [ ] Redukcia siete s posuvníkom, percentami, pôvodným a výsledným počtom trojuholníkov; zachovať originál, kontrolovať odchýlku a topológiu.
- [ ] Vizuálny G-code editor s porovnaním pred/po a opakovanou validáciou.
- [ ] Windows používateľské testy a kontrolované fyzické testy na konkrétnych tlačiarňach; výsledky zaznamenať samostatne pre každý profil.

## P2 – pokročilé funkcie
- [ ] Non-planar slicing: výškové pole, limity sklonu, obálka hlavy, kontrola kolízií; najprv simulácia, export až po overení.
- [ ] B3D Pilot: analýza tlačiteľnosti, návrhy orientácie a nastavení; zmeny iba po schválení používateľom.
- [ ] Automatické rozloženie dielov, porovnanie času/nákladov, lokálne parametre.
- [ ] Oddelené technologické moduly SLA/SLS/Metal a neskôr viacosová tlač; nezamieňať s FDM G-code.

## Podmienky vydania
P0 musí mať zdokumentované výsledky CI a Windows end-to-end testu pred označením za funkčný základ. Úspešná kompilácia nie je dôkaz tlačiteľnosti. Každý profil vyžaduje samostatné overenie; nepodporované kombinácie blokovať alebo jasne označiť. Bez fyzického overenia neoznačovať výstup ako bezpečný pre výrobnú tlač. Zachovať licencie, kontrolovať závislosti a nepoužívať vypínanie Defendera ako riešenie.
