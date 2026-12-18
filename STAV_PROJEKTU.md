# B3D SmartPrint Studio 1.7 DEV

Vývojová verzia pre Windows x64. Je určená na skúšanie prípravy modelov, rezov, dráh a experimentálneho výstupu. Fyzická tlač a bezpečnosť na konkrétnom stroji zostávajú neoverené.

## Rozsah a obmedzenia

| Oblasť | Aktuálny rozsah |
| --- | --- |
| Geometria | Binárne a textové STL v mm. Pri 3MF sa načíta podporovaná geometria s jednotkami a transformáciami. Nastavenia tlače, farby a materiály sa neprenášajú. Priamy import STEP chýba. |
| Podložka | Viac súborov sa načíta naraz ako jedna zostava. Novým otvorením sa aktuálna zostava nahradí. Úpravy sa týkajú celej zostavy. Zmeny si môžeš uložiť ako nový STL. |
| Sieť | Pracovná plocha prijíma najviac 2 milióny trojuholníkov. Na plný natívny výpočet platí limit 100 000 trojuholníkov. Pri väčšom modeli skús redukciu siete a skontroluj odchýlku. Neuzavretá sieť môže vyžadovať opravu v zdrojovom programe. |
| Rezanie | Rovinné a experimentálne zakrivené vrstvy, steny, výplň a náhľad pohybov. Platí limit 5 000 vrstiev, 600 000 dráh plánovača, 2 milióny bodov a 2,5 milióna pohybov. Pri zablokovanom exporte nad 250 000 pohybov sa mimo referencie Bambu zobrazia súradnice bez textovej kópie G-code. Výpočet môže skončiť aj skôr pri prekročení limitu zložitosti alebo neplatnej geometrii. |
| Podpery | Analýza orientácie, dutín a plôch bez opory. Natívna mriežka z podložky s dvomi kontaktnými vrstvami je dostupná na náhľad. Husté podpery majú experimentálny export pre rovinný Marlin do 0,20 mm po overení kontaktu. Mosty, oddeliteľnosť a fyzická tlač zostávajú neoverené. |
| Natívny výstup | Obmedzený experimentálny G-code s relatívnou extrúziou pre Marlin XYZ, prípadne s referenčnou podložkou pre podporované stroje Bambu. Export riedkej výplne je zablokovaný. Úspešná kontrola nezaručuje bezpečnosť štartovacích príkazov, presnosť mechaniky ani kvalitu výtlačku. |
| Kontrola externého G-code | Prehliadač lineárnych pohybov G0/G1. Pri oblúkoch a nepodporovaných príkazoch môže byť náhľad neúplný. Úprava kódu ani riadenie tlačiarne nie sú súčasťou prehliadača. |
| Externé nástroje | B3D reže samostatne. Z iných slicerov možno importovať profily. Import profilu nezaručuje kompatibilitu so strojom. |

## Čo overuje automatizácia

- Regresné testy kontrolujú geometriu, rezy, dráhy, výpočty a odmietnutie chybných vstupov.
- Test okna WPF vo Windows načíta STL s otvorom, prepne vrstvy, overí blokovanie exportu bez potvrdeného profilu, zmenší kocku a vráti zmenu. So syntetickými údajmi testuje aj export kocky, spätné načítanie pohybov a zrušenie starého výsledku po zmene nastavení.
- Test spúšťača pracuje so samostatným EXE. Simuluje odpovede GitHubu, overuje opätovné použitie súboru a poškodenú aktualizáciu. Spúšťa aj dávkový súbor v režime bez siete.
- Výsledky sú pri [konkrétnom behu GitHub Actions](https://github.com/B3dsk/b3d_smart_print_studio/actions/workflows/windows-build.yml). Žiadny z testov neposiela kód do tlačiarne.

Staršie dokumenty, plány a vývojové správy opisujú stav v čase ich vzniku. Pokyny na spustenie sú v [README](README.md).
