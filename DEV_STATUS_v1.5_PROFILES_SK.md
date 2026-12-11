> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio – pracovný stav v1.5 (BEZ ZIP)

## Rozsah tejto vývojovej iterácie

Nadväzuje na v1.4 WIP (geometria + odsadené steny + vizuálny náhľad) a pripravuje modul
`B3D.SmartPrint/Modules/Profiles` v C#/.NET 8.

### Implementované v zdrojovom kóde
- B3DProfileCatalog: import Orca/Bambu-kompatibilných `machine_model`, `machine`, `filament`, `process` JSON profilov z lokálneho priečinka. Limity počtu a veľkosti súborov, ukladanie zdrojovej cesty, bez distribúcie cudzieho obsahu.
- Dedenie `inherits`, globálne `OrcaFilamentLibrary`, explicitné `compatible_printers`, detekcia cyklov a nejednoznačného rodiča.
- Základný import PrusaSlicer vendor INI sekcií printer/filament/print a metadata printer_model (bez tvrdenia o úplnej kompatibilite formátov).
- Identifikačný katalóg 49 typov FDM materiálov (vrátane kompozitov); **bez** vymyslených výrobcom určených teplôt.
- Validácia kombinácie stroj/tryska + filament + proces: zdedenie, kompatibilita, výška vrstvy, uvedené teplotné limity, upozornenie na abrazívne filamenty a orientačný limit rýchlosti z objemového prietoku.
- Lokálne používateľské rozdielové profily: samostatné .b3d.json súbory v LocalAppData, bez prepisu výrobných originálov alebo falošnej výrobnej certifikácie.
- GUI: nová karta Tlačiarne/Profily, lokálne vyhľadanie profilov, manuálny import, filtrovanie konfigurácií, prezeranie parametrov, uloženie lokálnych úprav, základná validácia, prepojenie s Orca CLI (len originálny JSON).
- Základné odovzdanie absolútnych podporovaných parametrov profilu do B3D Native Preview a nastaviteľná výška vrstvy.
- Regresné scenáre (zdroj testov) pre dedenie, cykly, prietok, limit teploty, výber procesov, INI import, nemenný originál, záťaž 120 umelými profilmi.

### Overené v tomto prostredí
- XAML a csproj: syntakticky platné XML.
- 9 syntetických JSON profilov v C# testovacom zdroji: všetky boli parsovateľné cez Python JSON.
- XAML udalosti v MainWindow: 47 názvov handlerov má implementáciu.

### Ešte **neoverené**
- C# kompilácia projektu (v prostredí nie je dostupný .NET SDK/Windows WPF toolchain).
- Spustenie automatických C# testov vo Windows.
- Veľký **reálny** Orca/Bambu profilový strom a dedenie všetkých špecifických výrobných polí.
- Profilové podmienky založené na Orca expression jazyku (`compatible_printers_condition`) zostávajú nevyhodnotené a vyvolávajú varovanie.
- Správne konverzie všetkých typov Prusa INI a Cura profilov; Prusa INI obsahuje zatiaľ len základný parser.
- Skutočné výrobné rezanie a export vlastného enginu: naďalej blokované.
- Nativny slicer v1.4 stále odmieta komplikované konkávne geometrie a otvory.
- Priama tlač a komunikácia s hardvérom: nerozpracované v tejto iterácii.

### Pôvod tretích strán a licencie
- **Žiadne profily, binárne súbory ani cudzie zdrojové kódy Orca/Prusa/Bambu neboli kopírované do B3D projektu.**
- Umožnený je import zo samostatne nainštalovaných alebo používateľom dodaných adresárov.
- Pred distribúciou balíka s profilmi alebo externým backendom je potrebné osobitné posúdenie licencií.
- Dokumentácia Orca: https://github.com/OrcaSlicer/OrcaSlicer/wiki/how_to_create_profiles
- Dokumentácia Prusa: https://github.com/prusa3d/PrusaSlicer/wiki/Vendor-bundles-and-updating-process
- Používateľské Orca profily: https://github.com/OrcaSlicer/OrcaSlicer/wiki/user_profiles

### Nasledujúca priorita
1. Kompilovať pod Visual Studio na Windows a opraviť prípadné compile/runtime chyby.
2. Otestovať skutočný veľký Orca/Bambu profilový strom a profilové podmienky.
3. Doplnit profil Cura, verzovanie/update, viac extrudérov/hotendov, nozzle material a kalibračné profily.
4. Napojenie profilov na reálne modely podložiek, validáciu pracovného priestoru, preview dráh a bezpečný slicing.
5. Geometria: robustný polygon engine a generovanie výrobného G-kódu nezávislého slicera.

**Poznámka:** Neobsahuje inštalátor ani ZIP. Ide o rozpracovanú lokálnu zdrojovú vetvu.
