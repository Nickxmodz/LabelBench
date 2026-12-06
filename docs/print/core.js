// LabelBench web: printer models, QR codes, raster print jobs and status blocks.
// A port of the Windows app's Models.cs, QrCode.cs, RasterJob.cs and PrinterStatus.cs; the print jobs it builds are
// byte-for-byte the same. Runs in the browser and in Node (for tests).
(function (root) {
  "use strict";

  // ---- Models (Bluetooth LE printers only; the others need classic Bluetooth, which browsers can't reach) ----
  function tapes(...t) { const m = {}; for (const [mm, dots, offset] of t) m[mm] = { dots, offset }; return m; }
  const MODELS = [
    { name: "PT-N25BT", series: 0x41, code: 0x30, pins: 64, dpi: 180, margin: 28, autoCut: false, tested: true,
      tapes: tapes([6, 32, 16], [9, 50, 7], [12, 64, 0]) },
    { name: "PT-P320BT", series: 0x30, code: 0x83, pins: 128, dpi: 180, margin: 17, autoCut: false, tested: false,
      tapes: tapes([4, 18, 55], [6, 32, 48], [9, 50, 39], [12, 64, 32]) },
  ];
  for (const m of MODELS) {
    m.lineDots = Math.max(128, m.pins);
    m.lineBytes = m.lineDots / 8;
    m.headOffset = (m.lineDots - m.pins) / 2;
    m.isN25 = m.series === 0x41 && m.code === 0x30;
    m.tapeList = Object.keys(m.tapes).map(Number).sort((a, b) => a - b);
  }
  function area(m, tapeMm) {
    if (m.tapes[tapeMm]) return m.tapes[tapeMm];
    const fit = m.tapeList.filter(k => k <= tapeMm);
    return m.tapes[fit.length ? fit[fit.length - 1] : m.tapeList[0]];
  }
  const mmToDots = (m, mm) => Math.round(mm * m.dpi / 25.4);
  const dotsToMm = (m, dots) => dots * 25.4 / m.dpi;
  const tapeName = mm => (mm === 4 ? "3.5 mm" : mm + " mm");
  const modelFromStatus = (series, code) => MODELS.find(m => m.series === series && m.code === code) || null;
  const modelByName = name => MODELS.find(m => m.name.toLowerCase() === String(name).toLowerCase()) || MODELS[0];

  // ---- Raster job ----
  // PT-N25BT tape layout, measured on a real printer with a zero printer margin:
  const LEAD_IN = 90, CUT_AT_END = 56, MIN_JOB = 250;
  const extraPad = content => Math.max(0, Math.trunc((MIN_JOB - content - CUT_AT_END - LEAD_IN + 1) / 2));
  const endsDots = m => (m.isN25 ? 2 * LEAD_IN : 2 * m.margin);
  const cutLabelDots = (m, content) => (m.isN25 ? content + 2 * (LEAD_IN + extraPad(content)) : content + endsDots(m));

  // image: { width, height, bits } with bits[y * width + x] = 1 for dots that print. height = printable dots.
  function toLines(image, m, tapeMm) {
    const a = area(m, tapeMm);
    if (image.height !== a.dots) throw new Error(`Image height must be ${a.dots} for ${tapeName(tapeMm)} tape`);
    const extra = m.isN25 ? extraPad(image.width) : 0;
    const lines = [];
    for (let i = 0; i < extra; i++) lines.push(new Uint8Array(m.lineBytes));
    for (let x = 0; x < image.width; x++) {
      const line = new Uint8Array(m.lineBytes);
      for (let y = 0; y < a.dots; y++)
        if (image.bits[y * image.width + x]) {
          const pin = m.headOffset + a.offset + y;
          line[pin >> 3] |= 0x80 >> (pin & 7);
        }
      lines.push(line);
    }
    if (m.isN25) for (let i = 0; i < CUT_AT_END + LEAD_IN + extra; i++) lines.push(new Uint8Array(m.lineBytes));
    return lines;
  }

  function packBits(d) {
    const o = [];
    let i = 0;
    while (i < d.length) {
      let run = 1;
      while (i + run < d.length && run < 128 && d[i + run] === d[i]) run++;
      if (run >= 2) { o.push(257 - run, d[i]); i += run; continue; }
      const start = i++;
      while (i < d.length && i - start < 128 && !(i + 1 < d.length && d[i] === d[i + 1])) i++;
      o.push(i - start - 1);
      for (let k = start; k < i; k++) o.push(d[k]);
    }
    return o;
  }

  // pages: arrays of raster lines. On models without an automatic cutter the pages come out as one strip.
  function buildJob(pages, m, tapeMm) {
    const job = [];
    const add = a => { for (const b of a) job.push(b & 0xff); };
    add(new Array(m.pins > 128 ? 400 : 100).fill(0));   // invalidate
    add([0x1b, 0x40]);                                   // ESC @  initialize
    add([0x1b, 0x69, 0x61, 0x01]);                       // ESC i a 01  raster mode
    add([0x1b, 0x69, 0x21, 0x00]);                       // ESC i ! 00  automatic status notifications on
    const margin = m.isN25 ? 0 : m.margin;
    pages.forEach((lines, p) => {
      const n = lines.length;
      const page = pages.length === 1 || p === 0 ? 0 : p === pages.length - 1 ? 2 : 1;
      add([0x1b, 0x69, 0x7a, 0x84, 0x00, tapeMm, 0x00, n, n >> 8, n >> 16, n >> 24, page, 0x00]);   // ESC i z
      add([0x1b, 0x69, 0x4b, 0x08]);                                     // ESC i K  no chain printing
      add([0x1b, 0x69, 0x4d, m.autoCut ? 0x40 : 0x00]);                  // ESC i M  auto cut
      if (m.autoCut) add([0x1b, 0x69, 0x41, 0x01]);                      // ESC i A  cut every label
      add([0x1b, 0x69, 0x64, margin, margin >> 8]);                      // ESC i d  margin
      add([0x4d, 0x02]);                                                 // M 02  PackBits compression
      for (const line of lines) {
        const packed = packBits(line);
        add([0x47, packed.length, packed.length >> 8]);
        add(packed);
      }
      job.push(p === pages.length - 1 ? 0x1a : 0x0c);
    });
    return new Uint8Array(job);
  }

  // ---- Status block (32 bytes, starting 80 20) ----
  const ERR1 = [[0x01, "No tape"], [0x02, "End of tape"], [0x04, "Cutter jam"], [0x08, "Weak batteries"],
    [0x10, "Printer in use"], [0x20, "Printer turned off"], [0x40, "High-voltage adapter"], [0x80, "Fan error"]];
  const ERR2 = [[0x01, "Replace tape"], [0x02, "Expansion buffer full"], [0x04, "Transfer error"], [0x08, "Buffer full"],
    [0x10, "Cover open"], [0x20, "Overheating"], [0x40, "Black mark not detected"], [0x80, "System error"]];
  function parseStatus(b) {
    const errors = ERR1.filter(e => b[8] & e[0]).map(e => e[1]).concat(ERR2.filter(e => b[9] & e[0]).map(e => e[1]));
    // Weak batteries is a warning, not something that stops printing.
    const blocking = errors.filter(e => e !== "Weak batteries");
    return {
      raw: b, series: b[3], code: b[4], model: modelFromStatus(b[3], b[4]),
      tapeMm: b[10], mediaType: b[11], statusType: b[18], phase: b[19],
      errors, blocking, batteryLow: (b[8] & 0x08) !== 0,
      completed: b[18] === 0x01, errorReport: b[18] === 0x02,
    };
  }

  // ---- QR code (byte mode, level M or L, versions 1-6) ----
  const QR_TOTAL = [0, 26, 44, 70, 100, 134, 172];
  const QR_EC = [null, [[7, 1], [10, 1]], [[10, 1], [16, 1]], [[15, 1], [26, 1]], [[20, 1], [18, 2]], [[26, 1], [24, 2]], [[18, 2], [16, 4]]];
  const QR_ALIGN = [0, 0, 18, 22, 26, 30, 34];

  function qrEncode(text) {
    const data = new TextEncoder().encode(text);
    for (const level of [1, 0])
      for (let v = 1; v <= 6; v++) {
        const [ec, blocks] = QR_EC[v][level];
        const dataCw = QR_TOTAL[v] - ec * blocks;
        if (4 + 8 + data.length * 8 <= dataCw * 8) return qrBuild(v, level, ec, blocks, dataCw, data);
      }
    throw new Error(`Too much text for a label QR code (${data.length} bytes, max 134).`);
  }

  function gfMul(x, y) {
    let z = 0;
    for (let i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11d); z ^= ((y >> i) & 1) * x; }
    return z & 0xff;
  }
  function rsDivisor(degree) {
    const r = new Array(degree).fill(0); r[degree - 1] = 1;
    let root = 1;
    for (let i = 0; i < degree; i++) {
      for (let j = 0; j < degree; j++) { r[j] = gfMul(r[j], root); if (j + 1 < degree) r[j] ^= r[j + 1]; }
      root = gfMul(root, 2);
    }
    return r;
  }
  function rsRemainder(data, div) {
    const r = new Array(div.length).fill(0);
    for (const b of data) {
      const f = b ^ r[0];
      r.shift(); r.push(0);
      for (let i = 0; i < r.length; i++) r[i] ^= gfMul(div[i], f);
    }
    return r;
  }
  function qrMaskBit(mask, x, y) {
    switch (mask) {
      case 0: return (x + y) % 2 === 0;
      case 1: return y % 2 === 0;
      case 2: return x % 3 === 0;
      case 3: return (x + y) % 3 === 0;
      case 4: return (Math.floor(x / 3) + Math.floor(y / 2)) % 2 === 0;
      case 5: return (x * y) % 2 + (x * y) % 3 === 0;
      case 6: return ((x * y) % 2 + (x * y) % 3) % 2 === 0;
      default: return ((x + y) % 2 + (x * y) % 3) % 2 === 0;
    }
  }
  function qrDrawFormat(m, fn, size, level, mask) {
    const data = ((level === 0 ? 1 : 0) << 3) | mask;
    let rem = data;
    for (let i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
    const bits = ((data << 10) | rem) ^ 0x5412;
    const B = i => ((bits >> i) & 1) !== 0;
    const set = (x, y, d) => { m[y][x] = d; fn[y][x] = true; };
    for (let i = 0; i <= 5; i++) set(8, i, B(i));
    set(8, 7, B(6)); set(8, 8, B(7)); set(7, 8, B(8));
    for (let i = 9; i < 15; i++) set(14 - i, 8, B(i));
    for (let i = 0; i < 8; i++) set(size - 1 - i, 8, B(i));
    for (let i = 8; i < 15; i++) set(8, size - 15 + i, B(i));
    set(8, size - 8, true);
  }
  function qrPenalty(m, size) {
    let score = 0, dark = 0;
    for (let pass = 0; pass < 2; pass++)
      for (let a = 0; a < size; a++) {
        let run = 1;
        for (let b = 1; b <= size; b++) {
          const same = b < size && (pass === 0 ? m[a][b] === m[a][b - 1] : m[b][a] === m[b - 1][a]);
          if (same) run++;
          else { if (run >= 5) score += run - 2; run = 1; }
        }
        for (let b = 0; b + 10 < size; b++) {
          const G = k => (pass === 0 ? m[a][b + k] : m[b + k][a]);
          const core = G(0) && !G(1) && G(2) && G(3) && G(4) && !G(5) && G(6);
          if (core && !G(7) && !G(8) && !G(9) && !G(10)) score += 40;
          const core2 = G(4) && !G(5) && G(6) && G(7) && G(8) && !G(9) && G(10);
          if (core2 && !G(0) && !G(1) && !G(2) && !G(3)) score += 40;
        }
      }
    for (let y = 0; y < size; y++)
      for (let x = 0; x < size; x++) {
        if (m[y][x]) dark++;
        if (x + 1 < size && y + 1 < size && m[y][x] === m[y][x + 1] && m[y][x] === m[y + 1][x] && m[y][x] === m[y + 1][x + 1]) score += 3;
      }
    const total = size * size;
    score += Math.trunc(Math.abs(dark * 20 - total * 10) / total) * 10;
    return score;
  }
  function qrBuild(version, level, ecLen, blocks, dataCw, data) {
    const bits = [];
    const put = (v, n) => { for (let i = n - 1; i >= 0; i--) bits.push(((v >> i) & 1) !== 0); };
    put(4, 4); put(data.length, 8);
    for (const b of data) put(b, 8);
    put(0, Math.min(4, dataCw * 8 - bits.length));
    while (bits.length % 8) bits.push(false);
    const cw = [];
    for (let i = 0; i < bits.length; i += 8) { let b = 0; for (let j = 0; j < 8; j++) b = (b << 1) | (bits[i + j] ? 1 : 0); cw.push(b); }
    for (let pad = 0; cw.length < dataCw; pad ^= 1) cw.push(pad === 0 ? 0xec : 0x11);

    const per = dataCw / blocks, div = rsDivisor(ecLen);
    const dBlocks = [], eBlocks = [];
    for (let b = 0; b < blocks; b++) { const d = cw.slice(b * per, b * per + per); dBlocks.push(d); eBlocks.push(rsRemainder(d, div)); }
    const all = [];
    for (let i = 0; i < per; i++) for (const d of dBlocks) all.push(d[i]);
    for (let i = 0; i < ecLen; i++) for (const e of eBlocks) all.push(e[i]);

    const size = version * 4 + 17;
    const grid = () => Array.from({ length: size }, () => new Array(size).fill(false));
    const m = grid(), fn = grid();
    const set = (x, y, d) => { m[y][x] = d; fn[y][x] = true; };
    for (let i = 0; i < size; i++) { set(6, i, i % 2 === 0); set(i, 6, i % 2 === 0); }
    for (const [cx, cy] of [[3, 3], [size - 4, 3], [3, size - 4]])
      for (let dy = -4; dy <= 4; dy++)
        for (let dx = -4; dx <= 4; dx++) {
          const x = cx + dx, y = cy + dy;
          if (x < 0 || y < 0 || x >= size || y >= size) continue;
          const d = Math.max(Math.abs(dx), Math.abs(dy));
          set(x, y, d !== 2 && d !== 4);
        }
    if (version > 1) {
      const a = QR_ALIGN[version];
      for (let dy = -2; dy <= 2; dy++)
        for (let dx = -2; dx <= 2; dx++) set(a + dx, a + dy, Math.max(Math.abs(dx), Math.abs(dy)) !== 1);
    }
    qrDrawFormat(m, fn, size, level, 0);

    let bit = 0;
    for (let right = size - 1; right >= 1; right -= 2) {
      if (right === 6) right = 5;
      for (let vert = 0; vert < size; vert++)
        for (let j = 0; j < 2; j++) {
          const x = right - j, upward = ((right + 1) & 2) === 0, y = upward ? size - 1 - vert : vert;
          if (fn[y][x]) continue;
          if (bit < all.length * 8) m[y][x] = ((all[bit >> 3] >> (7 - (bit & 7))) & 1) !== 0;
          bit++;
        }
    }

    let best = null, bestScore = Infinity;
    for (let mask = 0; mask < 8; mask++) {
      const t = m.map(r => r.slice());
      for (let y = 0; y < size; y++)
        for (let x = 0; x < size; x++) if (!fn[y][x] && qrMaskBit(mask, x, y)) t[y][x] = !t[y][x];
      qrDrawFormat(t, fn.map(r => r.slice()), size, level, mask);
      const s = qrPenalty(t, size);
      if (s < bestScore) { bestScore = s; best = t; }
    }
    return best;   // best[y][x], true = dark
  }

  const api = { MODELS, area, mmToDots, dotsToMm, tapeName, modelFromStatus, modelByName,
    endsDots, cutLabelDots, toLines, buildJob, packBits, parseStatus, qrEncode,
    SERVICE: "a76eb9e0-f3ac-4990-84cf-3a94d2426b2b", charId: n => `a76eb9e${n}-f3ac-4990-84cf-3a94d2426b2b` };
  if (typeof module !== "undefined" && module.exports) module.exports = api; else root.LB = api;
})(this);
