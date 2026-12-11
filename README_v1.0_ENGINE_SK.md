> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D Engine v1.0 – rozšírené výpočtové jadro

Rozšírenie existujúceho WPF Visual Studio riešenia v0.9. Toto nie je hotový slicer.

## Implementované
- Geometry: read-only diagnostika topológie STL (otvorené a non-manifold hrany, orientácia, degenerované trojuholníky, plocha a podpísaný objem). Kontrola pracuje s kvantovanou súradnicovou toleranciou.
- Supports: identifikácia plôch smerujúcich nadol podľa normál a uhla; nejde o generovanie podpier ani analýzu prístupnosti z podložky.
- Machine: základná validácia rozmerov, osí a označenie neovereného profilu.
- Nesting: jednoduché konzervatívne 2D rozmiestnenie obdĺžnikových obálok s odstupom, bez rotácie a optimalizácie nepravidelných tvarov.
- Toolpaths: explicitná blokácia deklarácie pripravenosti vlastného výrobného G-kódu.
- SelfTest: pridané regresné testy nových modulov.

## Limity a bezpečnosť
Zatiaľ bez generovania podpier, opravnej geometrie, robustných Boolean operácií, kvalifikovaného slicing pipeline, firmware exportu, FEA simulácie, SLS/MJF alebo kovového stroja. Diagnostika watertight neposkytuje dôkaz netvoriacej sa samo-priesečnej plochy. Profil sa nesmie považovať za certifikovaný len na základe hodnoty flagu.

## Build
Vo Windows Visual Studio 2022 otvor B3D.SmartPrint.sln a spusti Build_Windows.bat. Nové moduly sú nezávislé od GUI, nie sú zatiaľ pripojené ku všetkým ovládačom rozhrania. V tomto prostredí nie je dotnet SDK; kompilácia a runtime testy musia prebehnúť na Windows. Inštalátor nie je súčasťou balíka.
