> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio NATIVE v0.9 – B3D Engine, prvý geometrický modul

Toto je **skutočný zdrojový projekt C# / WPF**, nie prebalený Python. Nový `Modules/Geometry/B3DSliceEngine.cs` obsahuje vlastný algoritmus priesečníkov trojuholníkov STL s výškovými rovinami, skladanie 2D obrysov, evidenciu otvorených reťazcov a kontrolu limitov. V Model Studio je tlačidlo **B3D Engine • Rezy vrstiev**, ktoré volá engine a zobrazuje počty vypočítaných vrstiev a obrysov.

## Moduly vlastného enginu – účel a stav

- **Geometry / STL** – import STL, základné transformácie, mirror, split disconnected shells: existujúce implementácie.
- **Slicing / Cross Sections** – nový geometrický rezací algoritmus: implementovaný na úrovni vrstvových priesečníkov a obrysov, nie plný výrobný slicer.
- **Slicing / Toolpaths** – budúci engine offsetov, perimetrov, top/bottom vrstiev: zatiaľ **nie je implementovaný**.
- **Infill** – budúci výpočtový modul vzorov a prechodov: **nie je implementovaný**.
- **Supports** – budúci engine pre kritické previsy a podpery: **nie je implementovaný**.
- **Nesting / Arrangement** – budúce rozloženie modelov na podložke / v objeme: **nie je implementované**.
- **Machine Profile / Post Processor** – budúce per-printer capability profiles a výrobný export: **nie je implementovaný**.
- **Simulation / Validation** – základný existujúci G-code analyzátor; nie fyzikálna simulácia teploty ani certifikácia.
- **Pilot** – existujúci poradenský AI panel; nesmie samostatne vykonávať neoverené zmeny výrobných súborov.

## Dôležité

Nové tlačidlo počíta iba **geometrické rezy**. Nie je dovolené z týchto dát vytvárať G-code priamo do stroja bez implementácie offsetov, extrúzie, materiálu a bezpečnostných kontrol. Pri kolineárnych, self-intersecting, coplanárnych a nevodotesných sieťach môže engine vykazovať otvorené reťazce; kvalita siete sa má preveriť.

GUI zatiaľ používa výšku 0,2 mm, limit 300 vrstiev a max 200 000 trojuholníkov. Dlhý výpočet beží mimo UI vlákna. V testovacom projekte je kocka s 10 a 5 vrstvami a overenie uzavretých obrysov.

## Testovanie

Na Windows vo Visual Studiu spusti `Build_Windows.bat`. Testovací projekt obsahuje nové kontroly. Tu nebolo možné spustiť .NET SDK na Windows, preto sa neuvádza úspešná kompilácia alebo certifikovaná pripravenosť.

Inštalátor sa nevytvára, podľa dohody.
