# Referencyjny zrzut ruchu — PCAN-USB Pro FD (2026-11-28)

Zapis z **PCAN-View** (sterownik OEM PEAK) podczas podpięcia do magistrali pojazdu
(prawdopodobnie Fiat 500e, C-CAN). Służy jako wzorzec do przyszłych testów: czy tanie
chińskie klony (candleLight/gs_usb, CH340 „USB-CAN-A" itd.) widzą **to samo** co PEAK.

- **Sprzęt:** PEAK PCAN-USB Pro FD (2 kanały), kanał z ruchem = CH1
- **Prędkość:** wg PCAN-View (najpewniej **500 kbit/s** — typowe C-CAN; do potwierdzenia)
- **Tryb:** nasłuch (Receive)
- **Uwaga:** ID `3E0` w danych niesie ASCII `4XNX066…` — fragment VIN (charakterystyczne dla 500e)

## Ramki (Receive/Transmit w PCAN-View)

| CAN-ID | DLC | Dane (hex)                | Okres [ms] | Licznik (w chwili zrzutu) |
|--------|-----|---------------------------|-----------:|--------------------------:|
| 0B4    | 7   | 00 01 00 00 00 F1 FE      |       10,0 | 2507 |
| 108    | 8   | 3D 09 00 3D 09 00 F0 AA   |       10,0 | 2506 |
| 15A    | 4   | 80 00 00 00               |       10,0 | 2506 |
| 1D7    | 8   | 00 00 00 00 00 00 00 00   |       10,0 | 2506 |
| 1D8    | 8   | 00 00 00 00 E0 00 77 90   |       20,0 | 1253 |
| 212    | 8   | 00 00 00 00 00 00 04 00   |       20,0 | 1253 |
| 340    | 8   | FF FF FF FF FF FF FF 07   |     1000,0 | 26 |
| 38C    | 8   | 07 EA 0B 0C 10 1A 00 21   |     1000,0 | 26 |
| 39E    | 3   | 01 10 00                  |     2000,1 | 13 |
| 3D1    | 8   | 00 00 00 36 00 00 00 00   |      500,0 | 51 |
| 3D2    | 8   | 90 00 00 F0 8C 00 00 00   |     1000,0 | 26 |
| 3E0    | 8   | 01 34 58 4E 58 30 36 36   |      100,1 | 252 |
| 3EE    | 8   | FE 00 28 00 00 00 00 07   |      100,0 | 251 |
| 3FD    | 8   | 07 16 69 26 00 00 00 00   |      500,0 | 51 |
| 5A8    | 8   | 10 00 00 40 00 00 09 D2   |     1000,0 | 26 |

## Jak użyć do porównania

1. Podłącz klon (np. candleLight) do tej samej magistrali, uruchom CAN_Tester_tomoff.
2. Auto-detekcja powinna wskazać tę samą prędkość (500k).
3. W widoku **Monitor** porównaj zestaw ID + okresy z tabelą powyżej.
   Klon jest OK, gdy widzi ten sam komplet ID z podobnymi okresami i licznikami rosnącymi równomiernie.
4. Braki pojedynczych ID lub „gubienie" ramek przy dużym ruchu = ograniczenie klona (firmware/USB).
