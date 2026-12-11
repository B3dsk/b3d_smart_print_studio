> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

> **Historický vývojový záznam.** Pôvodný text nižšie opisuje staršiu iteráciu; nepredstavuje aktuálne potvrdenie funkčnosti. Aktuálny stav je uvedený v hlavnom README a v STAV_PROJEKTU.md.

# B3D SmartPrint Studio NATIVE v0.7 — UI + Pilot source

Visual Studio 2022, C# / .NET 8 WPF. **Bez inštalátora** (odložený na koniec projektu).

## Nové
- Päť prepínateľných paliet: Dark Pro, Light Pro, Graphite Blue, Midnight Neon, Neutral Gray.
- Zaoblený štýl tlačidiel a upravené panely, základ práce s témami pomocou WPF DynamicResource.
- Jazykový výber SK, EN, CZ, DE, PL, FR, ES, IT, HU. Pozor: nové jazykové balíky obsahujú iba základné texty, technické menu ešte nie je komplet lokalizované.
- B3D Pilot: konfigurácia OpenAI, Azure OpenAI alebo lokálneho OpenAI-kompatibilného rozhrania, ručné odoslanie otázky, čítanie textovej odpovede, kopírovanie.
- Kľúč sa v aplikácii neukladá; preferencie témy a jazyka sú v %LOCALAPPDATA%/B3D/SmartPrint Studio/preferences.json.
- Zachované existujúce funkcie STL a G-code.

## Dôležité limity
- Pilot používa chat/completions kompatibilitu; konkrétne Azure deploymenty a lokálne servery môžu vyžadovať prispôsobenie endpointu.
- API kľúče zadávaj len pre dôveryhodné endpointy, s ohľadom na firemnú politiku. Pri odoslaní sa odošle text otázky, nie automaticky celý projekt.
- Pilot sám nespúšťa tlačiareň ani nemodifikuje G-code.
- UI je modernizovaná vývojová verzia, nie úplný profesionálny CAD ribbon.
- Netestované kompiláciou ani spustením na Windows v tomto prostredí: reálny build, runtime a integrácie musí overiť Windows/Visual Studio.

## Build
Otvoriť B3D.SmartPrint.sln a spustiť Build_Windows.bat. Projekt je cielený na net8.0-windows; vyžaduje kompatibilné SDK a Windows .NET Desktop Runtime (pokiaľ nepoužiješ self-contained publish). Build skripty zostali zachované.

## Vývojová štruktúra
- UI/: WPF okná a spracovanie používateľských akcií
- Core/: lokalizácia, používateľské cesty
- Modules/GCode, Modules/Geometry: samostatná doménová logika
- Resources/Languages: jazykové JSON
- External/Licenses: licencie knižníc
- runtime/: pracovné dáta

Nebol vytvorený žiadny inštalátor.
