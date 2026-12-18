# VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP

**B3D SmartPrint Studio • stav k 18. decembru 2026**

Aplikácia ako celok zatiaľ nefunguje ako hotový nástroj na prípravu 3D tlače. Toto označenie platí pre obe vetvy, vývojové zostavy aj stiahnuteľné balíky.

- **Účel aktuálnej verzie:** lokálny vývoj, reprodukcia chýb a skúšanie čiastkových implementácií.
- **Stav modulov:** rozpracované, neúplné a s neoverenými používateľskými postupmi. Prítomnosť zdrojového kódu alebo ovládacieho prvku nie je potvrdenie funkčnej vlastnosti.
- **Stav tlačového postupu:** ucelený tok model → nastavenia → slicovanie → náhľad → export → fyzická tlač nie je potvrdený ako funkčný. Táto verzia nie je určená na prípravu výrobnej tlače.
- **Stav overenia:** zelený build a self-testy potvrdzujú iba vykonané technické kontroly. Nepotvrdzujú kompletné GUI, kvalitu geometrie, všetky formáty ani kompatibilitu konkrétnej tlačiarne.
- **Označenie vydaní:** DEV / VO VÝVOJI. „Najnovšie vydanie“ označuje poradie publikovania, nie stabilitu alebo dokončenie produktu.
- **Staršie dokumenty:** README s číslami starších verzií, changelogy a priebežné správy sú historické vývojové záznamy. Ich pôvodné tvrdenia sa nemajú čítať ako potvrdenie aktuálnej funkčnosti.

Označenie možno zmeniť až po dokončení funkcií a zdokumentovanom overení celého používateľského postupu na Windows. Vývojová vetva obsahuje nové technické kontroly profilov, Orca CLI a experimentálnych nonplanárnych dráh.

Natívny B3D Slicer má rovinný aj deformačný režim, geometrický model rizika uzavretých dutín a porovnanie šiestich orientácií. Samostatný G-code export je experimentálny a podlieha kontrolám. Automatická tvorba vyberateľných podpier a fyzická tlač nie sú overené.
