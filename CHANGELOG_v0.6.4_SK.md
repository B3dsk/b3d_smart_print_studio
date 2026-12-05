# B3D SmartPrint Studio – NATIVE v0.6.4

## Oprava zlyhania po spustení cez F5
- `App.xaml` teraz smeruje na `UI/MainWindow.xaml` namiesto neexistujúcej cesty `MainWindow.xaml`.
- Do self-testu boli pridané dve kontroly: existencia `StartupUri` a súboru, na ktorý odkazuje.
- Zachovaný C#/.NET 8/WPF projekt, existujúce moduly a build/test skripty.

## Overenie
Staticky overené: XML/XAML syntax, prítomnosť cieľového súboru, archív ZIP. Spustenie WPF a build na Windows zatiaľ treba potvrdiť u používateľa.

## Postup
1. Rozbaľ ZIP do NOVÉHO priečinka.
2. Otvor `B3D.SmartPrint.sln`, spusti `Build_Windows.bat`.
3. Vo Visual Studiu vyber startup projekt B3D.SmartPrint a stlač F5.
4. Ak sa aplikácia neotvorí, pošli celú výnimku a Stack Trace.
