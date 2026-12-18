# B3D SmartPrint Studio 1.7 DEV

Vývojová verzia FDM slicera pre Windows 10 a 11 x64. V programe môžeš otvoriť model, upraviť jeho polohu, vypočítať vrstvy a pozrieť si pohyby trysky. Výstup zatiaľ nebol overený na fyzickej tlačiarni.

## Spustenie

1. Stiahni [START_B3D.bat z GitHub Releases](https://github.com/B3dsk/b3d_smart_print_studio/releases/download/dev/START_B3D.bat) a ulož si ho napríklad na pracovnú plochu.
2. Dvakrát naň klikni. Pri prvom spustení potrebuješ internet. Aplikácia sa stiahne bez ručného rozbaľovania alebo inštalácie .NET.
3. Na ďalšie spustenie používaj ten istý súbor. Pred aktualizáciou zavri otvorené okno Studia.

Spúšťač kontroluje SHA-256 podľa vydania `dev` na GitHube. Nové EXE sťahuje iba pri zmene. V prípade výpadku siete môže spustiť poslednú overenú kópiu v `%LOCALAPPDATA%\B3D SmartPrint Studio`. Starší spúšťač sťahuje celé EXE pri každom spustení. Nový spúšťač stačí stiahnuť raz.

## Prvý model za pár kliknutí

1. Na karte **Pracovná plocha** vyber **Ukážka**. Zobrazí sa kocka so stranou 20 mm. Šípkou vedľa **Ukážka** otvoríš ďalšie modely vrátane previsu alebo hranola s otvorom. Vlastný STL alebo 3MF môžeš presunúť myšou do okna.
2. Zvoľ **Bežná** a **Rozrezať na vrstvy**. Pri výške 0,20 mm vznikne 100 vrstiev. Na náhľad nepotrebuješ profil svojej tlačiarne ani OrcaSlicer.
3. V **Náhľade vrstiev** vyber zvislým posuvníkom vrstvu. Vodorovným prejdi jednotlivé pohyby. Skontroluj steny, výplň, presuny, čas aj dĺžku filamentu. Čas je odhad bez ohrevu a zrýchľovania.
4. Cez **Príprava** sa vráť k modelu. Po zmene nastavení alebo geometrie znova vypočítaj vrstvy.

Ľavé tlačidlo myši otáča pohľad, stredné ho posúva, pravé presúva model po podložke. Koliesko približuje. **Celok** zobrazí podložku, **Diel** priblíži model.

| Skratka | Činnosť |
| --- | --- |
| Ctrl + O | Otvoriť model |
| Ctrl + Enter | Vypočítať vrstvy |
| Esc | Zrušiť výpočet vrstiev |
| Ctrl + Z / Ctrl + Y | Vrátiť alebo zopakovať úpravu modelu |
| Delete | Vyprázdniť podložku |

## Tryska a prietok

Hneď pod výberom tlačiarne nastav priemer trysky a filamentu. Zmena trysky upraví výšku vrstvy, šírku stopy aj návrh polomeru špičky. Skutočné rozmery hotendu, teploty, prietok a rýchlosti treba overiť pre vlastný stroj a materiál.

- **Prietok (%)** upravuje množstvo extrudovaného materiálu. Hodnota 95 znamená 95 % vypočítaného objemu.
- **Max. tok (mm³/s)** obmedzuje rýchlosť tlače podľa objemu stopy po korekcii prietoku. Pod poľami je odhad limitu pre rovinnú stopu.
- **Tlač** a **Presun** sú samostatné rýchlosti v mm/s. Pri zakrivených dráhach sa uplatňuje aj limit osi Z.
- Pri Bambu P1S a H2S podporuje export referencie s jednou zhodnou tryskou 0,2 / 0,4 / 0,6 / 0,8 mm. Po zmene trysky načítaj novú referenciu. Na samotný náhľad ju nepotrebuješ.

## Porovnanie a aktualizácie

**Porovnať čas a spotrebu** vypočíta dráhy pre 0,12, 0,20 a 0,28 mm. Vyber riadok a stlač **Rozrezať na vrstvy**. Najkratší čas hodnotí len pohyby. Pri výbere skontroluj aj varovania a požadovaný detail.

V okne porovnania zadaj hustotu v g/cm³, cenu filamentu v €/kg a prevádzku v €/h. Predvolené hodnoty sú ilustračné. Odhad nezahŕňa ohrev a zrýchľovanie.

**Aktualizácie** v hornej lište skontrolujú nové vydanie. Pred potvrdením reštartu ulož model. Aplikácia používa zabudovaný spúšťač s kontrolou SHA-256 a aktualizuje kópiu v miestnom priečinku B3D.

## Podpery a nonplanar

- **Ukážka → Skúška podpier** nastaví rovinnú vrstvu 0,20 mm a plnú výplň. Vedľa referenčnej kocky je menší diel zdvihnutý o 2 mm. Skontroluj zlatú kontaktnú vrstvu a medzeru pod dielom.
- **Husté podpery** môžu prejsť experimentálnym exportom pre Marlin XYZ iba s plnou výplňou, rovinnou vrstvou do 0,20 mm a po kontrolách pokrytia a kolízií. Potvrdenie oddeliteľnosti vyžaduje predchádzajúce fyzické overenie rovnakého materiálu, vrstvy a stroja. Hustá podpera môže k dielu priľnúť. Samotný náhľad to neoverí.
- **Sklon dráhy** v náhľade rozlíši päť pásiem sklonu extrúzie podľa skutočných zmien XYZ. Presuny zostávajú sivé.

- Šípkou vedľa **Ukážka** vyber **Previs**, zapni **Podpery z podložky** a zvoľ **Rozrezať na vrstvy**. V náhľade môžeš filtrovať fialové podpery a zlaté kontaktné dráhy. Zmenou rozstupu ovplyvníš hustotu mriežky. Stĺpce musia mať voľnú cestu k podložke.
- Vyber **Zakrivená strecha** a **Porovnať rovinné a nonplanar**. Pri rovnakom nastavení sa prepočítajú rovinné vrstvy, zakrivený povrch a režim na zmenšenie previsu. Plocha bez opory je geometrický súčet cez vrstvy pred pridaním podpier. Nulový posun Z znamená rovinný výsledok. Klikni na variant a vypočítaj vrstvy.
- Pri kombinácii s nonplanar sa podpery mapujú do rovnakého zakriveného priestoru ako model. Medzera je jedna miestna vrstva. Oddeliteľnosť a mosty zatiaľ neboli overené.

## Export a kontrola

- **Nastavenia exportu** otvoria časť **Hotend a export G-code**. Predvolené údaje sú príklad. Zadaj parametre svojho stroja, materiálu a skutočné rozmery hotendu. Potvrď iba overené hodnoty a zopakuj výpočet. Pod **Výsledky kontrol** nájdeš dôvody prípadného zamietnutia.
- Natívne **Exportovať G-code…** je experimentálne. Vyžaduje plnú výplň a úspešné kontroly. Riedka výplň je dostupná na náhľad. Mriežkové podpery a kombinácia podpier s nonplanar sú iba na náhľad.
- Bambu P1S a H2S vyžadujú zodpovedajúcu referenčnú podložku z Bambu Studio. Pred použitím skontroluj aj štartovací a koncový kód referencie. Náhľad B3D ich nezobrazuje.
- Na karte **Kontrola G-code** môžeš preskúmať aj externý súbor. Zobrazenie dráh nenahrádza kontrolu kompatibility firmvéru ani fyzickú skúšku.
- Všetky vrstvy a dráhy počíta vlastné jadro B3D. Karta **Profily tlače** podporuje import a kontrolu profilov. Pri použití procesu v B3D skontroluj osobitne stroj, teploty a materiál.

Podrobnosti o podporovaných vstupoch, limitoch a testovaní sú v [stave projektu](STAV_PROJEKTU.md).

## Vývoj

Aplikácia používa WPF a `net8.0-windows`. Pre lokálny vývoj použi .NET SDK podľa `global.json` a .NET 8 runtime. `Build_Windows.bat` zostaví riešenie aj s testami. `Test_Windows.bat` spúšťa samostatné testy. `Publish_Windows_EXE.bat` vytvorí samostatný súbor pre Windows x64.

[GitHub Actions](https://github.com/B3dsk/b3d_smart_print_studio/actions/workflows/windows-build.yml) testuje zmeny vo Windows. Po úspešných kontrolách na vetve `main` zverejní otestovaný súbor EXE a spúšťač vo [vydaní dev](https://github.com/B3dsk/b3d_smart_print_studio/releases/tag/dev).

[Licencie externých súčastí](B3D.SmartPrint/External/Licenses/THIRD_PARTY_NOTICES.txt)
