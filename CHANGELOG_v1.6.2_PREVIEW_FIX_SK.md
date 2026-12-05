# B3D SmartPrint Studio v1.6.2 DEV

Nadväzuje na v1.6.1 DEV BUILD FIX.

- Opravený pád natívneho náhľadu pri poslednom riadku výplne mimo obrysu.
- Doplnených 6 regresných kontrol pre rozstupy 3, 3.3 a 16 mm na vnútornej oblasti 8 × 8 mm.
- Build_Windows.bat spúšťa Build_Windows.ps1. Výstup obnovy, kompilácie a self-testov sa zobrazuje a zapisuje do runtime/logs/last_build.log. Návratový kód zostáva zachovaný.

Overené: parsovanie XML projektov a XAML, nezávislý výpočet hraničných riadkov a integrita ZIP.
.NET SDK a Windows/WPF tu nie sú dostupné. C# kompilácia, self-testy a spustenie GUI NEBOLI vykonané. Ide o zdrojový DEV balík.

Ďalší krok: na Windows spustiť Build_Windows.bat; pri chybe priložiť runtime/logs/last_build.log. Po úspechu overiť Model Studio, Native Preview a import profilov.

Výrobný export vlastného enginu zostáva nedostupný. Konkávne obrysy, otvory a viac ostrovov nie sú implementované.
