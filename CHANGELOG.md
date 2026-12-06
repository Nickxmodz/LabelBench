# Changelog

## 0.1.0-beta (2026-12-06)

First public beta.

- Design labels with text, symbols and emoji, frames, QR codes, Code 128 barcodes and pictures, with a live preview.
- Batches: one label per line, copies, and numbered series, printed as one strip (or cut apart on printers with an automatic cutter).
- `{date}` and `{time}` in labels; saved designs (`.labelbench` files).
- Printers over Bluetooth LE (PT-N25BT, PT-P320BT) and classic Bluetooth (PT-P300BT, PT-P710BT, PT-P715eBT, PT-P910BT, PT-E310BT, PT-E560BT, PT-E720BT, PT-E920BT, PT-D460BT, PT-D610BT).
- Printer details: model, batteries, loaded tape; auto power-off setting on the PT-N25BT.
- Command line for printing and previews (`LabelBench help`).

Known limits:

- Only the PT-N25BT has been tested on a real printer. Other models may print upside down, off-centre or with uneven blank ends; please report how yours does.
- No USB or Wi-Fi connections yet.
- The app isn't code-signed, so Windows SmartScreen warns on first run.
