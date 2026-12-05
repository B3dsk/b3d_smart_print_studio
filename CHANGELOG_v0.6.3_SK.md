# B3D SmartPrint Studio NATIVE v0.6.3 – Build pipeline fix

- Testovací projekt B3D.SmartPrint.SelfTest pridaný priamo do B3D.SmartPrint.sln (Debug aj Release).
- `Build_Windows.bat` obnovuje závislosti CELÉHO riešenia a kompiluje oba projekty pred testom.
- `Test_Windows.bat` vždy robí samostatný restore testovacieho projektu.
- `Publish_Windows_EXE.bat` zastaví publikovanie pri zlyhaní buildu/testov.
- Zachované .NET 8 cieľové frameworky a globálne nastavenie SDK kompatibilné so stabilným .NET SDK 9.
- Odstránený dôvod pre NETSDK1004: chýbajúci `obj/project.assets.json` v samostatnom SelfTest projekte.

**Rozsah overenia:** kontrola súborov riešenia a skriptov, ZIP integrita. Nie je dostupné .NET SDK ani Windows na skutočnú kompiláciu v tomto prostredí.

Poznámka: Build nemá garantovať úspech všetkých budúcich testov; pri chybe vypíše zlyhaný krok.
