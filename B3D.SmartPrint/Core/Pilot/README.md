> **VO VÝVOJI — NEFUNKČNÝ A NEDOKONČENÝ PROTOTYP.** Aplikácia ako celok zatiaľ nie je použiteľný slicer. Funkcie môžu chýbať alebo zlyhávať. Úspešný build či čiastkový test nepotvrdzuje použiteľnosť ani správnosť tlačového výstupu.

B3D Pilot: v0.7 používa jednoduchý klient priamo v UI/MainWindow.xaml.cs. V ďalšom kroku ho presuň do oddeleného service/provider abstrahovaného modulu s retry policy, korporátnym proxy, bezpečným uložením kľúčov, auditom a testami pomocou lokálneho mock servera. AI nesmie zapisovať G-code bez schválenia.
