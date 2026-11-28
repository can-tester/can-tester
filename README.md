# CAN-Tester by tomoff

Samodzielny czytnik i rejestrator ramek **CAN / CAN FD** dla Windows — bez Pythona, w formie instalatora z automatyczną aktualizacją.

## Co to potrafi

- Podgląd ruchu na magistrali na żywo: zakładka **Trace** (ramki po kolei) i **Monitor** (grupowane po ID, z licznikiem i okresem).
- Nagrywanie do pliku **`.trc`** (format PCAN 2.1 — otwierany przez PCAN-View i python-can).
- Kreator połączenia: auto-skan sprzętu → wybór typu CAN, prędkości, trybu listen-only, z auto-detekcją prędkości.
- Zapamiętywanie ostatniego wyboru między uruchomieniami.

## Obsługiwany sprzęt (backendy)

Architektura jest wtyczkowa — nowy sprzęt = nowy backend (dokładany przez aktualizację).

| Backend | Sprzęt | Status |
|---|---|---|
| `gs_usb` | candleLight: CANable, CANable Pro, MKS, DSD TECH, Innomaker i klony (natywny USB / WinUSB) | ✅ działa |
| `slcan` | CANable z firmware slcan, CANtact (wirtualny port COM) | ✅ działa |
| `virtual` | symulator ramek (do testów bez sprzętu) | ✅ |
| `pcan` | PEAK PCAN-USB + klony (PCANBasic.dll) | ⏳ planowane |
| `usbcan-a` | tanie dongle CH340 „USB-CAN-A" | ⏳ planowane |

> CAN FD jest gotowe w warstwie oprogramowania (model ramki ma pola FD); realne FD włączy się, gdy podłączony sprzęt je wspiera.

## Budowanie

Wymaga **.NET SDK 8**.

```powershell
dotnet build CAN-Tester.sln -c Release
dotnet run --project src\CanReaderFD.App\CanReaderFD.App.csproj -c Release
```

## Wydanie + aktualizacja

Instalator i aktualizacje buduje [Velopack](https://velopack.io). Najprościej graficznym narzędziem:

```powershell
dotnet run --project tools\ReleasePublisher\ReleasePublisher.csproj -c Release
```

…albo skryptem `tools\publish-release.ps1`. Feed aktualizacji = **GitHub Releases** tego repo.

## Struktura

```
src/CanReaderFD.Core   - rdzeń: model ramki, backendy sprzętu, zapis .trc
src/CanReaderFD.App     - aplikacja WPF (kreator + okno główne, ciemny motyw)
tools/Probe             - konsolowa diagnostyka wykrywania sprzętu
tools/ReleasePublisher  - graficzny generator wydań
```

## Licencja

Projekt prywatny tomoff.
