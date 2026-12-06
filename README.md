# LabelBench

Design and print labels on **Brother P-touch Bluetooth label printers** from Windows, without the manufacturer's app.

**Website and download: https://nickxmodz.github.io/LabelBench/**

**No Windows? Print from your browser:** the PT-N25BT and PT-P320BT also work from https://nickxmodz.github.io/LabelBench/print/ in Chrome or Edge on Windows, Mac, Android and Chromebooks (beta). The page's code is in [`docs/print`](docs/print).

- One self-contained `LabelBench.exe`: no installer, no .NET install, no printer drivers.
- Text, symbols and emoji, frames, QR codes and barcodes, pictures, numbering and dates.
- Batches print as one strip (or are cut apart on printers with an automatic cutter), so you don't waste tape on every label.

> LabelBench is an independent project. It is not made, endorsed or supported by Brother Industries, Ltd.
> Brother and P-touch are trademarks of Brother Industries, Ltd., used here only to say which printers the app works with.

## Supported printers

| Model | Connection | Tapes | Cutter | Status |
|---|---|---|---|---|
| PT-N25BT | Bluetooth LE | 6–12 mm | manual | **tested** |
| PT-P320BT | Bluetooth LE | 3.5–12 mm | manual | untested |
| PT-P300BT | Bluetooth | 3.5–12 mm | manual | untested |
| PT-P710BT, PT-P715eBT | Bluetooth | 3.5–24 mm | automatic | untested |
| PT-P910BT | Bluetooth | 3.5–36 mm | automatic | untested |
| PT-E310BT, PT-D460BT | Bluetooth | 3.5–18 mm | manual | untested |
| PT-E560BT, PT-E720BT, PT-D610BT | Bluetooth | 3.5–24 mm | automatic | untested |
| PT-E920BT | Bluetooth | 3.5–36 mm | automatic | untested |

"Untested" means the model uses the same commands as the tested one and the app knows its print head and tapes, but nobody has printed on one with LabelBench yet. If you have one, please [report how it went](#reporting-a-printer) — it's how models become "tested".

USB and Wi-Fi connections are not supported yet.

## Getting started

1. Download `LabelBench.exe` from the [releases](../../releases) page and run it. Windows may warn that the app is from an unknown publisher: choose **More info → Run anyway**.
2. Turn the printer on. Close the Brother app on your phone, or turn off the phone's Bluetooth: the printer accepts one connection at a time.
3. Click **Printer...** → the app searches for printers → pick yours → **Use this printer**.
   - **Bluetooth LE printers (PT-N25BT, PT-P320BT): don't pair them in Windows Settings.** The app connects directly, and removes a Windows pairing if it finds one, because a pairing stops these printers from printing.
   - **Other Bluetooth printers** need a Windows pairing. The app pairs them for you; if that fails, pair the printer in **Settings → Bluetooth & devices** (PIN `0000` if asked).
4. Type your text. The preview updates as you go. Click **Print**.

| Tab | What's there |
|---|---|
| Text | font, size (0 = fit the tape), bold / italic / underline / strikethrough / outline, white on black, alignment, frames |
| Symbols | 50+ symbols and icons (★ ⚠ ⚡ 🏠 🔒 …) drawn before the text; any emoji can be typed into the box |
| Code & picture | QR code or Code 128 barcode after the text; a picture (logo or photo) before it, converted to black and white |
| Layout & batch | printer model, tape width, fixed length, one label per line, copies, numbering (`{n}`, `{n:000}`), `{date}` / `{time}` |

**Printer...** shows the model, batteries, the loaded tape and (PT-N25BT) the auto power-off time.
**Save / Open** keep label designs as `.labelbench` files (default folder `Documents\Labels`).

Print colour comes from the tape cassette; the printers print one colour at a time.

## Command line

```
LabelBench print "Hello"                          one label
LabelBench print "A\nB\nC" --each-line            three labels
LabelBench print "Box {n:00}" --number 10         Box 01 ... Box 10
LabelBench print "Wi-Fi" --qr "WIFI:T:WPA;S:Home;P:secret;;"
LabelBench print "DANGER" --symbol "⚠" --invert --frame rounded
LabelBench print --label kitchen.labelbench       print a saved design
LabelBench preview "Hi" --model PT-P710BT --tape 24 --out hi.png
LabelBench scan                                   list printers nearby
LabelBench use P710                               use the printer whose name contains "P710"
LabelBench info                                   printer, batteries, tape
LabelBench models                                 supported models
```

`LabelBench help` lists every option. Settings (chosen printer, last design) are kept in `%APPDATA%\LabelBench\settings.json`.

## Reporting a printer

If you try LabelBench on a model marked "untested", please open an issue with:

- the model, and the output of `LabelBench info`;
- whether the label printed, and whether it was the right way up, centred on the tape, and cut where expected;
- a photo of the label if anything looks off.

## Building

Requires the .NET 10 SDK.

```
cd src\LabelBench
dotnet publish -c Release -o ..\..\dist
```

The result is one self-contained `dist\LabelBench.exe`. The app uses only .NET and the Bluetooth APIs built into Windows 10/11; there are no third-party packages.

How the printers are driven is described in [docs/PROTOCOL.md](docs/PROTOCOL.md).

## License

LabelBench is free for personal and other noncommercial use under the [PolyForm Noncommercial License 1.0.0](LICENSE.md): you may use, copy, change and share it, but not for commercial purposes.

For commercial use (for example, using it in a business or bundling it with a product), contact the author through the repository's issues for a commercial license.

Required Notice: Copyright 2026 Nickxmodz
