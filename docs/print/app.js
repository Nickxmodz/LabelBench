// LabelBench web: the editor, the label renderer (canvas) and the Bluetooth LE connection.
(function () {
  "use strict";
  const LB = window.LB;
  const $ = id => document.getElementById(id);

  // ---------------------------------------------------------------- design
  const FONTS = {
    sans: 'system-ui, "Segoe UI", Roboto, Arial, sans-serif',
    arial: "Arial, Helvetica, sans-serif",
    serif: 'Georgia, "Times New Roman", serif',
    mono: 'Consolas, "Courier New", monospace',
    heavy: 'Impact, "Arial Black", sans-serif',
  };
  const SYMBOL_FONT = '"Segoe UI Symbol", "Noto Sans Symbols 2", "Noto Sans Symbols", "Apple Symbols", sans-serif';
  const SYMBOLS = ["★", "⚠", "✓", "✗", "♥", "☎", "✉", "⚡", "♻", "☀", "❄", "➜", "⌂", "✂", "☕", "♫", "⚙", "⚑"];
  const STORE = "labelbench-web-design";

  const defaults = { text: "Hello", font: "sans", size: 0, bold: true, italic: false, underline: false, outline: false,
    invert: false, align: "center", frame: "none", symbol: "", qr: "", copies: 1, model: "PT-N25BT", tape: 12 };
  let design = Object.assign({}, defaults);
  try { Object.assign(design, JSON.parse(localStorage.getItem(STORE) || "{}")); } catch (e) { /* ignore */ }

  // ---------------------------------------------------------------- rendering
  // A label is rendered on a canvas, then made pure black and white: what the preview shows is exactly what prints.
  function canvas(w, h) {
    const c = document.createElement("canvas");
    c.width = Math.max(1, Math.ceil(w)); c.height = Math.max(1, Math.ceil(h));
    const g = c.getContext("2d", { willReadFrequently: true });
    g.fillStyle = "#fff"; g.fillRect(0, 0, c.width, c.height); g.fillStyle = "#000"; g.strokeStyle = "#000";
    return [c, g];
  }
  const fontCss = (d, px) => `${d.italic ? "italic " : ""}${d.bold ? "bold " : ""}${px}px ${FONTS[d.font] || FONTS.sans}`;

  function lineMetrics(g) {
    const t = g.measureText("Hgjy");
    const asc = t.fontBoundingBoxAscent || t.actualBoundingBoxAscent * 1.1;
    const desc = t.fontBoundingBoxDescent || t.actualBoundingBoxDescent * 1.3;
    return { asc, lh: asc + desc };
  }

  // Emoji and pictographs (with their variation selectors and joiners) are drawn as solid shapes, not as text.
  const EMOJI = /(\p{Extended_Pictographic}[︎️]?(?:‍\p{Extended_Pictographic}[︎️]?)*)/u;

  function renderText(d, text, height) {
    const lines = text.replace(/\r\n/g, "\n").split("\n");
    const [, mg] = canvas(1, 1);
    let px = d.size;
    if (!(px > 0)) {   // fit the tape: largest size whose lines fit 92% of the height
      let lo = 4, hi = Math.max(200, height * 2);
      for (let i = 0; i < 20; i++) {
        const mid = (lo + hi) / 2;
        mg.font = fontCss(d, mid);
        if (lineMetrics(mg).lh * lines.length <= height * 0.92) lo = mid; else hi = mid;
      }
      px = lo;
    }
    mg.font = fontCss(d, px);
    const { asc, lh } = lineMetrics(mg);
    const cap = mg.measureText("H").actualBoundingBoxAscent || px * 0.7;   // height of capital letters
    const emojiH = Math.max(4, Math.round(cap * 1.1));
    // Each line as runs of text and emoji; emoji are pre-drawn at capital-letter height.
    const runs = lines.map(l => l.split(EMOJI).filter(t => t !== "").map(t =>
      EMOJI.test(t) ? { img: renderGlyphs(t, emojiH) } : { text: t, w: mg.measureText(t).width }));
    const gapE = Math.round(px * 0.06);
    for (const line of runs) for (const r of line) if (r.img) r.w = r.img.width + 2 * gapE;
    const widths = runs.map(line => line.reduce((s, r) => s + r.w, 0));
    const slack = d.italic ? px * 0.2 : 0;
    const w = Math.max(1, Math.ceil(Math.max(...widths) + slack) + 2);
    const [c, g] = canvas(w, height);
    g.font = fontCss(d, px);
    g.textBaseline = "alphabetic";
    const top = (height - lh * lines.length) / 2;
    const baselines = [];
    runs.forEach((line, i) => {
      const y = top + i * lh + asc;
      baselines.push(y);
      let x = d.align === "left" ? 1 : d.align === "right" ? w - 1 - widths[i] - slack : (w - widths[i]) / 2;
      const x0 = x;
      for (const r of line) {
        if (r.img) g.drawImage(r.img, Math.round(x + gapE), Math.round(y - cap / 2 - r.img.height / 2));
        else if (d.outline) { g.lineWidth = Math.max(1, px / 24); g.strokeText(r.text, x, y); }
        else g.fillText(r.text, x, y);
        x += r.w;
      }
      if (d.underline && widths[i] > 0 && lines[i].trim()) {
        const t = Math.max(1, Math.round(px / 14));
        g.fillRect(x0, Math.round(y + Math.max(1, px * 0.08)), widths[i], t);
      }
    });
    // Where the capital letters sit, so a symbol next to the text can match them.
    c.capTop = baselines[0] - cap;
    c.capBottom = baselines[baselines.length - 1];
    c.singleLine = lines.length === 1;
    return c;
  }

  // Draws symbols or emoji as a solid black shape, cropped to the ink and scaled to the given height.
  function renderGlyphs(symbols, target) {
    const big = 160;
    // Ask for the plain (text) form of a symbol where there is one, instead of a colour emoji.
    const s = Array.from(symbols).map((ch, i, a) => (/[︎️‍]/.test(ch) || /[︎️]/.test(a[i + 1] || "") ? ch : ch + "︎")).join("");
    const [, mg] = canvas(1, 1);
    mg.font = `${big * 0.7}px ${SYMBOL_FONT}`;
    const [src, g] = canvas(mg.measureText(s).width + 20, big + 40);
    g.font = `${big * 0.7}px ${SYMBOL_FONT}`;
    g.textBaseline = "middle";
    g.fillText(s, 10, (big + 40) / 2);
    // Crop to the ink (anything not near-white, so colour emoji become silhouettes).
    const px = g.getImageData(0, 0, src.width, src.height).data;
    let x0 = src.width, y0 = src.height, x1 = -1, y1 = -1;
    for (let y = 0; y < src.height; y++)
      for (let x = 0; x < src.width; x++) {
        const i = (y * src.width + x) * 4;
        if (px[i] + px[i + 1] + px[i + 2] < 600) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
      }
    if (x1 < 0) return canvas(1, target)[0];
    const w = x1 - x0 + 1, h = y1 - y0 + 1;
    const [c, cg] = canvas(Math.max(1, Math.round(w * target / h)), target);
    cg.imageSmoothingQuality = "high";
    cg.drawImage(src, x0, y0, w, h, 0, 0, c.width, target);
    // Silhouette: every non-white pixel prints; the rest is made transparent so it can sit on anything.
    const img = cg.getImageData(0, 0, c.width, c.height), p = img.data;
    for (let i = 0; i < p.length; i += 4) {
      const ink = p[i] + p[i + 1] + p[i + 2] < 600;
      p[i] = p[i + 1] = p[i + 2] = 0; p[i + 3] = ink ? 255 : 0;
    }
    cg.putImageData(img, 0, 0);
    return c;
  }

  // The symbol part before the text: as tall as the capital letters (a little more for one line), centred on them;
  // without text, 90% of the tape.
  function renderSymbols(symbols, height, textPart) {
    let target = Math.floor(height * 0.9), centre = height / 2;
    if (textPart) {
      const caps = textPart.capBottom - textPart.capTop;
      target = Math.min(target, Math.round(caps * (textPart.singleLine ? 1.15 : 1)));
      centre = (textPart.capTop + textPart.capBottom) / 2;
    }
    const glyphs = renderGlyphs(symbols, Math.max(4, target));
    const [c, g] = canvas(glyphs.width, height);
    g.drawImage(glyphs, 0, Math.round(centre - glyphs.height / 2));
    return c;
  }

  function renderQr(data, height) {
    const q = LB.qrEncode(data), n = q.length, scale = Math.max(1, Math.floor(height / n)), quiet = 2 * scale;
    const [c, g] = canvas(n * scale + 2 * quiet, height);
    const top = Math.floor((height - n * scale) / 2);
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (q[y][x]) g.fillRect(quiet + x * scale, top + y * scale, scale, scale);
    return c;
  }

  function drawFrame(g, frame, width, height, w) {
    switch (frame) {
      case "box":
        g.fillRect(0, 0, width, w); g.fillRect(0, height - w, width, w); g.fillRect(0, 0, w, height); g.fillRect(width - w, 0, w, height);
        break;
      case "double":
        for (const o of [0, 2]) {
          g.fillRect(o, o, width - 2 * o, 1); g.fillRect(o, height - 1 - o, width - 2 * o, 1);
          g.fillRect(o, o, 1, height - 2 * o); g.fillRect(width - 1 - o, o, 1, height - 2 * o);
        }
        break;
      case "rounded": {
        const r = Math.floor(height / 3);
        g.lineWidth = w;
        g.beginPath();
        g.roundRect(w / 2, w / 2, width - w - 1, height - w - 1, r);
        g.stroke();
        break;
      }
      case "brackets": {
        const arm = Math.floor(Math.min(width / 4, height / 3));
        for (const x of [0, width - w]) g.fillRect(x, 0, w, height);
        for (const y of [0, height - w]) { g.fillRect(0, y, arm, w); g.fillRect(width - arm, y, arm, w); }
        break;
      }
    }
  }

  // Fills in {date} and {time}, and {n} for numbered copies.
  function fill(s, n) {
    const now = new Date();
    s = s.replace(/\{date\}/g, now.toLocaleDateString()).replace(/\{time\}/g, now.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }));
    if (n != null) s = s.replace(/\{n(?::(0+))?\}/g, (m, z) => String(n).padStart(z ? z.length : 1, "0"));
    return s;
  }

  // One label: returns a black-and-white canvas whose height is the printable dots for the tape.
  function renderLabel(d, m, n) {
    const dots = LB.area(m, d.tape).dots;
    const gap = LB.mmToDots(m, 1.5);
    const frameW = d.frame === "none" ? 0 : d.frame === "double" ? 4 : 2;
    const inset = d.frame === "none" ? 0 : frameW + 2;
    const inner = dots - 2 * inset;
    const text = fill(d.text, n), qr = fill(d.qr, n);
    const parts = [];
    const textPart = text.trim() || (!d.symbol.trim() && !qr) ? renderText(d, text, inner) : null;
    if (d.symbol.trim()) parts.push(renderSymbols(d.symbol.trim(), inner, textPart));
    if (textPart) parts.push(textPart);
    if (qr) parts.push(renderQr(qr, inner));
    const pad = d.frame !== "none" ? inset + 3 : d.invert ? LB.mmToDots(m, 1.5) : 1;
    const content = parts.reduce((s, p) => s + p.width, 0) + gap * (parts.length - 1);
    const width = content + 2 * pad;
    const [c, g] = canvas(width, dots);
    let x = d.align === "left" ? pad : d.align === "right" ? width - pad - content : Math.floor((width - content) / 2);
    for (const p of parts) { g.drawImage(p, x, inset + Math.floor((inner - p.height) / 2)); x += p.width + gap; }
    drawFrame(g, d.frame, width, dots, frameW);
    threshold(c, g, d.invert);
    return c;
  }

  function threshold(c, g, invert) {
    const img = g.getImageData(0, 0, c.width, c.height), p = img.data;
    for (let i = 0; i < p.length; i += 4) {
      let dark = (p[i] + p[i + 1] + p[i + 2]) / 3 < 128;
      if (invert) dark = !dark;
      p[i] = p[i + 1] = p[i + 2] = dark ? 0 : 255; p[i + 3] = 255;
    }
    g.putImageData(img, 0, 0);
  }

  // All copies as one strip with dashed cut marks (so only the first label pays the blank lead-in).
  function renderStrip(d, m) {
    const count = Math.max(1, Math.min(50, d.copies | 0));
    const numbered = /\{n(?::0+)?\}/.test(d.text + d.qr);
    const parts = [];
    for (let i = 0; i < count; i++) parts.push(renderLabel(d, m, numbered ? i + 1 : null));
    if (parts.length === 1) return parts[0];
    const gap = LB.mmToDots(m, 2), dots = parts[0].height;
    const [c, g] = canvas(parts.reduce((s, p) => s + p.width, 0) + (parts.length - 1) * (2 * gap + 1), dots);
    let x = 0;
    parts.forEach((p, i) => {
      g.drawImage(p, x, 0); x += p.width;
      if (i < parts.length - 1) { x += gap; for (let y = 0; y < dots; y += 6) g.fillRect(x, y, 1, 3); x += 1 + gap; }
    });
    return c;
  }

  function toImage(c) {
    const p = c.getContext("2d").getImageData(0, 0, c.width, c.height).data, bits = new Uint8Array(c.width * c.height);
    for (let i = 0; i < bits.length; i++) bits[i] = p[i * 4] < 128 ? 1 : 0;
    return { width: c.width, height: c.height, bits };
  }

  // ---------------------------------------------------------------- Bluetooth LE
  // Brother's BLE service: data goes to characteristic e3 in packets [06 F0 nWrites 00] + payload, each acknowledged
  // on e3 with 06 F0 01; 32-byte status blocks arrive on e4.
  class Printer {
    constructor(log) { this.log = log; this.acks = []; this.ackWaiters = []; this.statuses = []; this.statusWaiters = []; this.statusBuf = []; this.writeSize = 20;
      // Fixed handler functions, so retrying a connection never adds a second copy.
      this.dataHandler = e => this.onData(new Uint8Array(e.target.value.buffer, e.target.value.byteOffset, e.target.value.byteLength));
      this.statusHandler = e => this.onStatus(new Uint8Array(e.target.value.buffer, e.target.value.byteOffset, e.target.value.byteLength));
    }

    static async choose() {
      return navigator.bluetooth.requestDevice({
        filters: [{ services: [LB.SERVICE] }, { namePrefix: "PT-N25" }, { namePrefix: "PT-P320" }],
        optionalServices: [LB.SERVICE],
      });
    }

    async connect(device) {
      this.device = device;
      let lastError;
      for (let attempt = 1; attempt <= 4; attempt++) {
        try {
          this.log(attempt === 1 ? "Connecting..." : `Printer not answering, retrying (${attempt}/4)...`);
          const server = await device.gatt.connect();
          const service = await server.getPrimaryService(LB.SERVICE);
          this.data = await service.getCharacteristic(LB.charId(3));
          this.status = await service.getCharacteristic(LB.charId(4));
          this.data.addEventListener("characteristicvaluechanged", this.dataHandler);
          this.status.addEventListener("characteristicvaluechanged", this.statusHandler);
          await this.data.startNotifications();
          await this.status.startNotifications();
          await this.chooseWriteSize();
          return await this.getStatus();
        } catch (e) {
          lastError = e;
          try { device.gatt.disconnect(); } catch (x) { /* ignore */ }
          if (e && e.name === "NotFoundError" && attempt === 1 && String(e.message).includes("service")) break;
          await sleep(1500);
        }
      }
      throw lastError || new Error("Could not connect");
    }

    onData(b) {
      if (!(b.length === 3 && b[0] === 0x06 && b[1] === 0xf0 && b[2] === 0x01)) dbg(`e3 notify [${hexBytes(b)}]`);
      if (b.length === 3 && b[0] === 0x06 && b[1] === 0xf0) {
        const w = this.ackWaiters.shift(); if (w) w(b); else this.acks.push(b);
      }
    }
    onStatus(b) {
      for (const x of b) this.statusBuf.push(x);
      // Status blocks are 32 bytes starting 80 20; they may arrive split over notifications.
      while (this.statusBuf.length) {
        const start = this.statusBuf.findIndex((x, i) => x === 0x80 && this.statusBuf[i + 1] === 0x20);
        if (start < 0) { this.statusBuf = this.statusBuf.slice(-1); return; }
        if (this.statusBuf.length - start < 32) { this.statusBuf = this.statusBuf.slice(start); return; }
        const s = LB.parseStatus(Uint8Array.from(this.statusBuf.slice(start, start + 32)));
        dbg(`status type ${s.statusType} phase ${s.phase} err ${hexBytes([s.raw[8], s.raw[9]])} tape ${s.tapeMm}  [${hexBytes(s.raw)}]`);
        this.statusBuf = this.statusBuf.slice(start + 32);
        const w = this.statusWaiters.shift(); if (w) w(s); else this.statuses.push(s);
      }
    }
    nextAck(ms) { return this.acks.length ? Promise.resolve(this.acks.shift()) : waitFor(this.ackWaiters, ms, "The printer didn't acknowledge the data"); }
    nextStatus(ms) { return this.statuses.length ? Promise.resolve(this.statuses.shift()) : waitFor(this.statusWaiters, ms, "The printer didn't report its status"); }

    async sendPacket(payload, size) {
      const writes = Math.ceil((payload.length + 4) / size);
      const packet = new Uint8Array(payload.length + 4);
      packet.set([0x06, 0xf0, writes, 0x00]); packet.set(payload, 4);
      this.acks = [];
      for (let i = 0; i < packet.length; i += size) await this.data.writeValueWithoutResponse(packet.slice(i, i + size));
    }

    // Finds the largest write the connection carries intact: a full-size packet of zeros (ignored by the printer)
    // ending in a status request. If the status comes back, nothing was cut off.
    async chooseWriteSize() {
      const forced = Number(new URLSearchParams(location.search).get("write"));
      if (forced >= 20) { this.writeSize = forced; return; }
      for (const size of [509, 244, 182, 20]) {
        try {
          const payload = new Uint8Array(size - 4);
          payload.set([0x1b, 0x69, 0x53], payload.length - 3);   // ESC i S
          this.statuses = [];
          await this.sendPacket(payload, size);
          const ack = await this.nextAck(1500);
          if (ack[2] !== 0x01) continue;
          await this.nextStatus(1500);
          this.writeSize = size;
          dbg(`write size ${size}`);
          return;
        } catch (e) { dbg(`write size ${size} failed: ${e.message}`); this.ackWaiters = []; this.statusWaiters = []; }
      }
      this.writeSize = 20;
    }

    async write(bytes, onProgress) {
      const per = this.writeSize * 8 - 4;
      for (let off = 0; off < bytes.length; off += per) {
        await this.sendPacket(bytes.subarray(off, Math.min(off + per, bytes.length)), this.writeSize);
        const ack = await this.nextAck(bytes.length > 1024 ? 10000 : 3000);
        if (ack[2] !== 0x01) throw new Error("The printer rejected the data. Try again.");
        if (onProgress) onProgress(Math.min(1, (off + per) / bytes.length));
      }
    }

    async getStatus() {
      this.statuses = [];
      await this.write(Uint8Array.of(0x1b, 0x69, 0x53));
      return this.nextStatus(5000);
    }

    async print(job, onProgress) {
      this.statuses = [];
      dbg(`sending job: ${job.length} bytes in packets of ${this.writeSize * 8 - 4}`);
      await this.write(job, onProgress);
      dbg("job sent");
      for (;;) {
        const s = await this.nextStatus(60000);
        if (s.blocking.length || s.errorReport) throw new Error("Printer: " + (s.blocking.join(", ") || "error"));
        if (s.completed) { await this.reset(); return s; }
      }
    }

    // What the Windows app sends after every print: clears the printer's receive state (64 x 00, ESC @).
    async reset() {
      try { await sleep(300); await this.write(Uint8Array.from([...new Array(64).fill(0), 0x1b, 0x40])); dbg("reset sent"); }
      catch (e) { dbg("reset failed: " + e.message); }
    }

    async disconnect() {
      await this.reset();
      try { this.device.gatt.disconnect(); } catch (e) { /* ignore */ }
    }
  }

  function waitFor(list, ms, message) {
    return new Promise((resolve, reject) => {
      const t = setTimeout(() => { const i = list.indexOf(done); if (i >= 0) list.splice(i, 1); reject(new Error(message)); }, ms);
      const done = v => { clearTimeout(t); resolve(v); };
      list.push(done);
    });
  }
  const sleep = ms => new Promise(r => setTimeout(r, ms));

  // Debug log (add ?debug to the address): every status block and step, with times.
  const DEBUG = new URLSearchParams(location.search).has("debug");
  const t0 = Date.now();
  const hexBytes = b => Array.from(b, x => x.toString(16).padStart(2, "0")).join(" ");
  function dbg(text) {
    if (!DEBUG) return;
    const el = document.getElementById("debug-log");
    if (el) el.textContent += `${((Date.now() - t0) / 1000).toFixed(2).padStart(7)}  ${text}
`;
  }

  // ---------------------------------------------------------------- UI
  let printer = null, model = LB.modelByName(design.model), busy = false, strip = null;

  function count(event, title) {
    if (window.goatcounter && window.goatcounter.count) window.goatcounter.count({ path: event, title, event: true });
  }
  function status(text, kind) { const s = $("status"); s.textContent = text; s.className = "status " + (kind || ""); }

  function fillTapes() {
    const sel = $("tape");
    sel.innerHTML = "";
    for (const mm of model.tapeList) sel.add(new Option(LB.tapeName(mm), mm));
    if (!model.tapes[design.tape]) design.tape = model.tapeList[model.tapeList.length - 1];
    sel.value = design.tape;
  }

  function load() {
    $("text").value = design.text;
    $("font").value = design.font; $("size").value = design.size || "";
    for (const k of ["bold", "italic", "underline", "outline", "invert"]) $(k).checked = !!design[k];
    $("align").value = design.align; $("frame").value = design.frame;
    $("symbol").value = design.symbol; $("qr").value = design.qr; $("copies").value = design.copies;
    $("model").value = model.name;
    fillTapes();
  }

  function read() {
    design.text = $("text").value;
    design.font = $("font").value; design.size = Number($("size").value) || 0;
    for (const k of ["bold", "italic", "underline", "outline", "invert"]) design[k] = $(k).checked;
    design.align = $("align").value; design.frame = $("frame").value;
    design.symbol = $("symbol").value; design.qr = $("qr").value.trim();
    design.copies = Math.max(1, Math.min(50, Number($("copies").value) || 1));
    design.tape = Number($("tape").value);
    design.model = model.name;
    try { localStorage.setItem(STORE, JSON.stringify(design)); } catch (e) { /* ignore */ }
  }

  function preview() {
    read();
    try {
      strip = renderStrip(design, model);
      $("error").textContent = "";
    } catch (e) {
      strip = null;
      $("error").textContent = e.message;
    }
    const view = $("preview");
    const vg = view.getContext("2d");
    if (!strip) { view.width = 1; view.height = 1; vg.clearRect(0, 0, 1, 1); return; }
    // Shown at a readable size with square, unblurred dots.
    const scale = Math.max(1.5, 128 / strip.height);
    view.width = strip.width; view.height = strip.height;
    vg.drawImage(strip, 0, 0);
    view.style.width = Math.round(strip.width * scale) + "px";
    view.style.height = Math.round(strip.height * scale) + "px";
    const mm = LB.dotsToMm(model, LB.cutLabelDots(model, strip.width));
    $("length").textContent = `~${Math.round(mm)} mm of ${LB.tapeName(design.tape)} tape`;
  }

  function setModel(m) {
    model = m;
    $("model").value = m.name;
    fillTapes();
    $("untested").hidden = m.tested;
  }

  function setConnected(name, s) {
    $("connect").textContent = "Disconnect";
    $("print").disabled = false;
    const tape = s.tapeMm ? `${LB.tapeName(s.tapeMm)} tape` : "no tape";
    status(`Connected to ${name}: ${s.model.name}, ${tape}${s.batteryLow ? ", batteries weak" : ""}.`, "ok");
  }

  async function onConnect() {
    if (busy) return;
    if (printer) {
      busy = true;
      await printer.disconnect();
      printer = null; busy = false;
      $("connect").textContent = "Connect printer";
      $("print").disabled = true;
      status("Disconnected.");
      return;
    }
    let device;
    try { device = await Printer.choose(); } catch (e) { if (e.name !== "NotFoundError") status(e.message, "err"); return; }
    busy = true;
    const p = new Printer(t => status(t));
    try {
      const s = await p.connect(device);
      if (!s.model) {
        await p.disconnect();
        status(`This printer (model code ${hex(s.series)} ${hex(s.code)}) isn't supported in the browser yet. Try the Windows app.`, "err");
        return;
      }
      printer = p;
      device.addEventListener("gattserverdisconnected", () => {
        if (printer !== p) return;
        printer = null;
        $("connect").textContent = "Connect printer";
        $("print").disabled = true;
        status("The printer disconnected (it may have turned itself off). Connect again to print.");
      });
      setModel(s.model);
      if (s.tapeMm && s.model.tapes[s.tapeMm]) $("tape").value = s.tapeMm;
      preview();
      setConnected(device.name || s.model.name, s);
      count("web-connect", "Web: printer connected (" + s.model.name + ")");
    } catch (e) {
      status(connectHelp(e), "err");
    } finally { busy = false; }
  }

  function connectHelp(e) {
    const msg = (e && e.message) || String(e);
    if (/service|GATT|connect/i.test(msg))
      return "Couldn't talk to the printer. Turn it off and on, close the P-touch app on your phone, and try again. " +
             "On Windows, if the printer is paired in Bluetooth settings, remove it there first.";
    return msg;
  }
  const hex = b => b.toString(16).toUpperCase().padStart(2, "0");

  async function onPrint() {
    if (!printer || busy) return;
    busy = true; $("print").disabled = true;
    try {
      // Use the tape that's actually loaded.
      const s = await printer.getStatus();
      if (!s.tapeMm) throw new Error("No tape in the printer.");
      if (s.blocking.length) throw new Error("Printer: " + s.blocking.join(", "));
      if (s.model.tapes[s.tapeMm] && Number($("tape").value) !== s.tapeMm) { $("tape").value = s.tapeMm; }
      preview();
      if (!strip) throw new Error($("error").textContent || "Nothing to print");
      const lines = LB.toLines(toImage(strip), model, design.tape);
      const job = LB.buildJob([lines], model, design.tape);
      status("Sending label...");
      await printer.print(job, f => status(`Sending label... ${Math.round(f * 100)}%`));
      status("Done. Cut the label.", "ok");
      count("web-print", "Web: label printed (" + model.name + ")");
    } catch (e) {
      status(e.message, "err");
    } finally {
      busy = false; $("print").disabled = !printer;
    }
  }

  function init() {
    const sym = $("symbols");
    for (const s of SYMBOLS) {
      const b = document.createElement("button");
      b.type = "button"; b.textContent = s; b.title = "Add " + s;
      b.addEventListener("click", () => { $("symbol").value += s; preview(); });
      sym.appendChild(b);
    }
    const msel = $("model");
    for (const m of LB.MODELS) msel.add(new Option(m.name + (m.tested ? "" : " (untested)"), m.name));
    load();
    setModel(model);
    $("tape").value = design.tape;
    document.querySelectorAll("#editor input, #editor select, #editor textarea").forEach(el =>
      el.addEventListener(el.tagName === "SELECT" || el.type === "checkbox" ? "change" : "input", preview));
    msel.addEventListener("change", () => { setModel(LB.modelByName(msel.value)); preview(); });
    $("clear-symbol").addEventListener("click", () => { $("symbol").value = ""; preview(); });
    $("connect").addEventListener("click", onConnect);
    $("print").addEventListener("click", onPrint);

    const supported = !!(navigator.bluetooth && window.isSecureContext);
    $("web-version").textContent = "web v4";
    $("unsupported").hidden = supported;
    if (DEBUG) {
      $("debug").hidden = false;
      $("copy-log").addEventListener("click", () => navigator.clipboard.writeText($("debug-log").textContent));
    }
    $("connect").disabled = !supported;
    if (supported && navigator.bluetooth.getAvailability)
      navigator.bluetooth.getAvailability().then(ok => { if (!ok) status("Bluetooth is off or missing on this device.", "err"); });
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(preview);
    preview();
  }

  window.addEventListener("DOMContentLoaded", init);
})();
