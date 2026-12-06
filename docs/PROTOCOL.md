# How LabelBench talks to the printers

Notes for contributors. Facts marked *measured* were checked on a PT-N25BT; the rest are what the app assumes for the other models.

## Transports

### Bluetooth LE (PT-N25BT, PT-P320BT)

Service `a76eb9e0-f3ac-4990-84cf-3a94d2426b2b`:

| Char | Properties | Use |
|---|---|---|
| `…e1` | read | encrypted path from the printer (not used) |
| `…e2` | write | encrypted path to the printer (not used) |
| `…e3` | write-without-response, notify | **data to the printer**, framed; acks come back here |
| `…e4` | notify | **32-byte status blocks** from the printer |

**Framing on e3** (*measured*). Data is split into packets of up to `8 × (MTU − 5) − 4` bytes. Each packet is `06 F0 <n> 00` + payload, where `n` is the number of BLE writes the packet takes (`ceil((len + 4) / (MTU − 5))`), sent as writes of `MTU − 5` bytes. After each packet the printer notifies `06 F0 01` (ok) or `06 F0 02` (error) on e3; wait for it before sending the next. Unframed data mostly prints but ends in a "transfer error".

**Don't pair.** With a Windows pairing, GATT calls to the printer time out (*measured*). The app removes a pairing if it finds one.

### Classic Bluetooth (the other models)

A serial port (RFCOMM, SPP UUID `00001101-…`) carrying the raster commands below unframed. Status blocks arrive on the same stream. The printer must be paired; the app pairs it (accepting the confirmation, or PIN `0000`).

## Commands

Brother's P-touch raster command set:

```
00 ×100 (×400 on 560-dot heads)   invalidate
1B 40                   ESC @  initialize
1B 69 61 01             ESC i a  raster mode
1B 69 21 00             ESC i !  automatic status notifications on
-- per page --
1B 69 7A 84 00 w 00 n0 n1 n2 n3 p 00   ESC i z  print info (w = tape mm, n = raster lines, p = 0 first / 1 middle / 2 last page)
1B 69 4B 08             ESC i K  no chain printing
1B 69 4D 00|40          ESC i M  auto cut off / on
1B 69 41 01             ESC i A  cut every label (auto-cut models)
1B 69 64 lo hi          ESC i d  margin in dots
4D 02                   TIFF / PackBits compression
47 len_lo len_hi <data> one raster line
0C | 1A                 print (more pages follow) | print and feed (last page)
```

`ESC i ! 00` matters on the PT-N25BT (*measured*): without it the printer prints the whole label and then shows **Transfer error**. With it, it sends phase-change → printing-completed → phase-change status blocks.

`ESC i S` (`1B 69 53`) asks for a status block.

## Status block

32 bytes, starting `80 20 42`:

| Byte | Meaning |
|---|---|
| 3, 4 | model code (e.g. `41 30` PT-N25BT, `30 76` PT-P710BT, `30 78` PT-P910BT; the full list is in `Models.cs`) |
| 8, 9 | error flags (byte 8 `0x01` no tape, `0x08` weak batteries; byte 9 `0x04` transfer error, `0x10` cover open) |
| 10 | tape width in mm (3.5 mm tape reports 4) |
| 11 | media type (`01` laminated, `03` non-laminated, `11` heat-shrink tube, …) |
| 18 | status type (0 reply, 1 printing completed, 2 error, 6 phase change) |
| 19 | phase (0 ready, 1 printing) |
| 24, 25 | tape and text colour (0 on Btag tapes, which don't report colour) |

The PT-N25BT reports only "weak batteries", not a level.

## Geometry

Each model has a print head of 64, 128 or 560 dots. A raster line is at least 128 dots (16 bytes); a 64-dot head sits in its middle (dots 32–95). For each tape width the model has a number of printable dots and an offset into the head; both are in the table in `Models.cs`. Heads up to 128 dots print at 180 dpi, 560-dot heads at 360 dpi.

## PT-N25BT tape layout (*measured*)

The app sends a margin (`ESC i d`) of 0, which works and wastes least. Every job starts with ~12.7 mm of blank: the tape between the cutter and the head after the last cut. 56 blank lines after the content put the cut exactly at the content's end. Jobs shorter than ~250 lines appear to be padded by the printer at the start. The app centres labels: it leaves the same blank after the content as before it, and splits any padding over both ends.

Other models use the manufacturer's default margin instead; their lead-in hasn't been measured.

## Auto power-off (PT-N25BT, *measured*)

`1B 69 55 41 01 p` reads it (reply: one byte); `1B 69 55 41 00 p n` sets it. `p` = `00` on AC power, `01` on battery; `n` is in minutes (`n = 1` turned the printer off after about a minute). Factory values: AC 20, battery 10. Other models may use a different scale, so the app doesn't offer the setting for them.
