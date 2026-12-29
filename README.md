# Baterie zařízení

Malá aplikace pro oznamovací oblast Windows 10 (verze 2004 a novější) a Windows 11 na x64.

1. Stáhni a spusť aplikaci. [BaterieZarizeni.exe](https://github.com/SiNsterV/baterie-zarizeni/releases/latest/download/BaterieZarizeni.exe)
2. Najeď myší na ikonu baterie vedle hodin. Pokud ji Windows schoval, otevři nabídku **^**. Ikonu můžeš z této nabídky přetáhnout na viditelnou část lišty.
3. Pravým tlačítkem na ikoně otevřeš nabídku **Obnovit** a **Ukončit**.

Přehled se aktualizuje každých 30 sekund. Animace přehledu a ukazatelů baterie respektují nastavení Windows. Aplikace podporuje baterie hlášené Windows u Bluetooth zařízení, standardní službu baterie u Bluetooth LE a kompatibilní zařízení Logitech HID++ přes USB. U DualSense a DualSense Edge se orientační stav zobrazí, když ho ovladač posílá přes USB nebo v rozšířeném Bluetooth hlášení. U připojených zařízení bez dostupného stavu se zobrazí **Bez údaje**.

- **DualSense přes Bluetooth.** Pravým tlačítkem na ikoně vyber **Načíst baterii DualSense přes Bluetooth…**. Rozšířený režim vydrží do vypnutí ovladače a může ovlivnit hry používající DirectInput.
- **Niceboy Stellar.** Pokud Windows procento neposkytne, aplikace při otevření přehledu nebo ručním obnovení načte orientační stav z řídicího kanálu sluchátek. Při dalším najetí použije naměřenou hodnotu po dobu jedné minuty.

## Sestavení

K sestavení použij .NET SDK 10 nebo novější. Výsledný soubor `dist\BaterieZarizeni.exe` obsahuje běhové prostředí.

```powershell
dotnet publish .\BaterieZarizeni\BaterieZarizeni.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\dist
```

Popis vstupních zpráv a příkazů pro čtení baterie je ve zdrojovém kódu. [DualSense v Linuxu](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c), [režimy DualSense v SDL](https://wiki.libsdl.org/SDL3/SDL_HINT_JOYSTICK_ENHANCED_REPORTS), [Logitech HID++](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c), [baterie sluchátek v PipeWire](https://github.com/PipeWire/pipewire/blob/master/spa/plugins/bluez5/backend-native.c)
