import { Canvas, Canvas2dFilterBackend, Ellipse, FabricImage, Line, PencilBrush, Point, Rect, StaticCanvas, Textbox, filters, setFilterBackend, util } from "fabric";
import { canvasBlob, makePreview, scaledCanvas } from "./photo-files.js";

// Fabric's WebGL filters cut off pictures larger than one texture. The 2D ones handle a full camera file,
// and they give the same result on the small working copy and on the full-size export.
setFilterBackend(new Canvas2dFilterBackend());

const WORK_SIDE = 1600;
const HISTORY = 60;
export const ADJUSTMENTS = [
  ["brightness", "Brightness"], ["contrast", "Contrast"], ["highlights", "Highlights"], ["shadows", "Shadows"],
  ["warmth", "Warmth"], ["tint", "Tint"], ["saturation", "Saturation"], ["vibrance", "Vibrance"],
  ["sharpen", "Sharpen", 0], ["blur", "Blur", 0],
];
const NEUTRAL = Object.fromEntries(ADJUSTMENTS.map(([key]) => [key, 0]));
export const LOOKS = [
  ["", "None"], ["Grayscale", "Black and white"], ["Sepia", "Sepia"], ["Vintage", "Vintage"], ["Kodachrome", "Kodachrome"],
  ["Technicolor", "Technicolor"], ["Polaroid", "Polaroid"], ["Brownie", "Brownie"],
];
export const CROPS = [["free", "Free", 0], ["original", "Original shape"], ["square", "Square", 1], ["a4", "A4 upright", 210 / 297], ["a4l", "A4 sideways", 297 / 210], ["3x2", "3 : 2", 1.5], ["2x3", "2 : 3", 2 / 3]];

/** Three box blurs, which come close to a Gaussian. The time does not depend on the radius. */
function blurPixels(data, width, height, radius) {
  const line = new Uint8ClampedArray(Math.max(width, height) * 4);
  const pass = (start, step, count) => {
    for (let i = 0; i < count; i += 1) for (let c = 0; c < 4; c += 1) line[i * 4 + c] = data[start + i * step + c];
    const last = count - 1;
    for (let c = 0; c < 4; c += 1) {
      let sum = 0;
      for (let k = -radius; k <= radius; k += 1) sum += line[Math.min(last, Math.max(0, k)) * 4 + c];
      for (let i = 0; i < count; i += 1) {
        data[start + i * step + c] = sum / (radius * 2 + 1);
        sum += line[Math.min(last, i + radius + 1) * 4 + c] - line[Math.max(0, i - radius) * 4 + c];
      }
    }
  };
  for (let round = 0; round < 3; round += 1) {
    for (let y = 0; y < height; y += 1) pass(y * width * 4, 4, width);
    for (let x = 0; x < width; x += 1) pass(x * 4, width * 4, height);
  }
}

/** All slider adjustments in one pass. Sizes are relative to the photo, so the export matches the screen. */
class PhotoAdjust extends filters.BaseFilter {
  static type = "PhotoAdjust";
  static defaults = NEUTRAL;
  isNeutralState() { return ADJUSTMENTS.every(([key]) => !this[key]); }
  applyTo2d({ imageData: { data, width, height } }) {
    const side = Math.max(width, height);
    if (this.blur > 0) blurPixels(data, width, height, Math.max(1, Math.round(side * 0.0001 * this.blur)));
    const soft = this.sharpen > 0 ? new Uint8ClampedArray(data) : null;
    if (soft) blurPixels(soft, width, height, Math.max(1, Math.round(side * 0.0007)));
    const sharpen = this.sharpen / 50;
    const gain = this.contrast >= 0 ? 1 + this.contrast / 80 : 1 + this.contrast / 125;
    const lift = this.brightness / 250;
    const warmth = this.warmth / 700;
    const tint = this.tint / 900;
    const [highlights, shadows] = [this.highlights / 40, this.shadows / 40];
    const saturation = 1 + this.saturation / 100;
    const vibrance = this.vibrance / 100;
    for (let i = 0; i < data.length; i += 4) {
      let r = data[i], g = data[i + 1], b = data[i + 2];
      if (soft) { r += (r - soft[i]) * sharpen; g += (g - soft[i + 1]) * sharpen; b += (b - soft[i + 2]) * sharpen; }
      r = (r / 255 - 0.5) * gain + 0.5 + lift + warmth + tint / 2;
      g = (g / 255 - 0.5) * gain + 0.5 + lift - tint;
      b = (b / 255 - 0.5) * gain + 0.5 + lift - warmth + tint / 2;
      const light = Math.min(1, Math.max(0, 0.299 * r + 0.587 * g + 0.114 * b));
      const dark = 1 - light;
      const shift = shadows * light * dark * dark * dark + highlights * dark * light * light * light;
      r += shift; g += shift; b += shift;
      if (saturation !== 1 || vibrance) {
        const grey = 0.299 * r + 0.587 * g + 0.114 * b;
        const colour = Math.min(1, Math.max(r, g, b) - Math.min(r, g, b));
        const amount = Math.max(0, saturation + vibrance * (1 - colour));
        r = grey + (r - grey) * amount; g = grey + (g - grey) * amount; b = grey + (b - grey) * amount;
      }
      data[i] = r * 255; data[i + 1] = g * 255; data[i + 2] = b * 255;
    }
  }
}

function filtersFor(doc) {
  return [new PhotoAdjust({ ...doc.adjust }), ...(doc.look ? [new filters[doc.look]()] : [])];
}

/** Average colour just outside a circle, and how uneven it is. */
function ring(data, width, height, cx, cy, radius) {
  const sum = [0, 0, 0];
  let squares = 0;
  const steps = 24;
  for (let i = 0; i < steps; i += 1) {
    const x = Math.round(cx + Math.cos(i * Math.PI * 2 / steps) * radius);
    const y = Math.round(cy + Math.sin(i * Math.PI * 2 / steps) * radius);
    const at = (Math.min(height - 1, Math.max(0, y)) * width + Math.min(width - 1, Math.max(0, x))) * 4;
    for (let c = 0; c < 3; c += 1) { sum[c] += data[at + c]; squares += data[at + c] ** 2; }
  }
  const mean = sum.map((value) => value / steps);
  return { mean, spread: squares / steps - mean.reduce((total, value) => total + value * value, 0) };
}

/** Covers a blemish with a nearby patch, shifted to match the colour around it, with a soft edge. */
function applyRepair(canvas, { x, y, r, dx, dy }) {
  const context = canvas.getContext("2d", { willReadFrequently: true });
  const { width, height } = canvas;
  const radius = Math.max(2, r * width);
  const reach = Math.ceil(radius * 1.3);
  const [cx, cy] = [x * width, y * height];
  const [sx, sy] = [cx + dx * width, cy + dy * width];
  const left = Math.max(0, Math.floor(Math.min(cx, sx) - reach)), top = Math.max(0, Math.floor(Math.min(cy, sy) - reach));
  const right = Math.min(width, Math.ceil(Math.max(cx, sx) + reach)), bottom = Math.min(height, Math.ceil(Math.max(cy, sy) + reach));
  if (right <= left || bottom <= top) return;
  const area = context.getImageData(left, top, right - left, bottom - top);
  const source = new Uint8ClampedArray(area.data);
  const [w, h] = [area.width, area.height];
  const around = ring(source, w, h, cx - left, cy - top, radius * 1.15).mean;
  const patch = ring(source, w, h, sx - left, sy - top, radius * 1.15).mean;
  const [ox, oy] = [Math.round(sx - cx), Math.round(sy - cy)];
  for (let py = 0; py < h; py += 1) for (let px = 0; px < w; px += 1) {
    const distance = Math.hypot(px + left - cx, py + top - cy) / radius;
    const [qx, qy] = [px + ox, py + oy];
    if (distance >= 1.15 || qx < 0 || qy < 0 || qx >= w || qy >= h) continue;
    const mix = distance < 0.8 ? 1 : (1.15 - distance) / 0.35;
    for (let c = 0; c < 3; c += 1) {
      const at = (py * w + px) * 4 + c;
      area.data[at] = source[at] * (1 - mix) + (source[(qy * w + qx) * 4 + c] + around[c] - patch[c]) * mix;
    }
  }
  context.putImageData(area, left, top);
}

function bake(source, repairs) {
  const canvas = scaledCanvas(source);
  repairs.forEach((repair) => applyRepair(canvas, repair));
  return canvas;
}

const CENTRED = { originX: "center", originY: "center", objectCaching: false };
const isItem = (object) => object.role === "item";

async function buildObjects(doc, element) {
  const base = new FabricImage(element, { ...doc.base, ...CENTRED, selectable: false, evented: false, role: "base" });
  base.scaleX *= doc.width / element.width;
  base.scaleY *= doc.height / element.height;
  base.filters = filtersFor(doc);
  base.applyFilters();
  const items = await util.enlivenObjects(structuredClone(doc.items));
  items.forEach((item) => item.set({ role: "item", objectCaching: false }));
  return [base, ...items];
}

export class PhotoEditor {
  constructor(element, onChange) {
    this.onChange = onChange;
    this.canvas = new Canvas(element, { backgroundColor: "#ffffff", preserveObjectStacking: true, uniScaleKey: null });
    this.tool = "select";
    this.brush = { color: "#8A3F7A", width: 10, repair: 24 };
    this.zoom = 1;
    this.history = [];
    this.position = -1;
    const notify = () => this.notify();
    ["selection:created", "selection:updated", "selection:cleared"].forEach((name) => this.canvas.on(name, notify));
    this.canvas.on("object:modified", ({ target }) => { if (target?.role !== "crop") this.commit(); });
    this.canvas.on("text:editing:exited", () => this.commit());
    this.canvas.on("path:created", ({ path }) => { path.set({ role: "item", objectCaching: false }); this.commit(); });
    this.canvas.on("mouse:down", ({ e }) => { if (this.tool === "repair" && this.doc) this.repairAt(this.canvas.getScenePoint(e)); });
    ["object:moving", "object:scaling"].forEach((name) => this.canvas.on(name, ({ target }) => { if (target.role === "crop") this.keepCropInside(target); }));
    this.canvas.on("after:render", ({ ctx }) => this.drawCropShade(ctx));
  }

  async open(image, savedJson) {
    this.image = image;
    this.source = scaledCanvas(image, WORK_SIDE);
    const { width, height } = this.source;
    const saved = savedJson ? JSON.parse(savedJson) : null;
    const doc = saved?.v === 1 && Math.abs(saved.width / saved.height - width / height) < 0.01 ? saved : this.blank();
    await document.fonts.ready;
    await this.show(doc);
    this.history = [JSON.stringify(this.read())];
    this.position = 0;
    this.savedAt = this.history[0];
    this.notify();
  }

  blank() {
    const { width, height } = this.source;
    return {
      v: 1, width, height, page: { x: 0, y: 0, w: width, h: height }, straighten: 0, adjust: { ...NEUTRAL }, look: "", repairs: [], items: [],
      base: { left: width / 2, top: height / 2, angle: 0, scaleX: 1, scaleY: 1, flipX: false, flipY: false },
    };
  }

  async show(doc) {
    const turn = this.turn = (this.turn || 0) + 1;
    const element = bake(this.source, doc.repairs);
    const objects = await buildObjects(doc, element);
    if (this.disposed || turn !== this.turn) return;
    this.crop = null;
    this.canvas.discardActiveObject();
    this.canvas.remove(...this.canvas.getObjects());
    this.doc = structuredClone(doc);
    this.base = objects[0];
    this.canvas.add(...objects);
    this.setTool(this.tool === "crop" ? "select" : this.tool);
    this.layout();
  }

  /** The current state as plain data: what undo, saving and the full-size export all use. */
  read() {
    const { left, top, angle, scaleX, scaleY, flipX, flipY } = this.base;
    const active = this.canvas.getActiveObject();
    // Objects in a multiple selection report positions relative to it, so close the selection first.
    if (active?.type === "activeselection") this.canvas.discardActiveObject();
    return {
      ...this.doc,
      base: { left, top, angle, scaleX: scaleX * this.source.width / this.doc.width, scaleY: scaleY * this.source.height / this.doc.height, flipX, flipY },
      items: this.canvas.getObjects().filter(isItem).map((object) => object.toObject()),
    };
  }

  commit() {
    if (!this.base || this.disposed) return;
    window.clearTimeout(this.timer);
    this.timer = null;
    const next = JSON.stringify(this.read());
    if (next !== this.history[this.position]) {
      this.history = [...this.history.slice(0, this.position + 1), next].slice(-HISTORY);
      this.position = this.history.length - 1;
    }
    this.notify();
  }

  /** Sliders move many times a second. They become one undo step. */
  commitSoon() {
    window.clearTimeout(this.timer);
    this.timer = window.setTimeout(() => this.commit(), 400);
    this.notify();
  }

  async step(by) {
    if (this.timer) this.commit();
    const next = this.position + by;
    if (this.crop || !this.history[next]) return;
    this.position = next;
    await this.show(JSON.parse(this.history[next]));
    this.notify();
  }

  async reset() {
    await this.show(this.blank());
    this.commit();
  }

  notify() {
    if (!this.doc || this.disposed) return;
    const active = this.canvas.getActiveObject();
    this.onChange({
      adjust: { ...this.doc.adjust }, look: this.doc.look, straighten: this.doc.straighten, tool: this.tool, cropping: Boolean(this.crop),
      brush: { ...this.brush }, zoom: this.zoom, canUndo: this.position > 0 || Boolean(this.timer), canRedo: this.position < this.history.length - 1,
      dirty: Boolean(this.timer) || this.history[this.position] !== this.savedAt,
      size: [this.doc.page.w, this.doc.page.h].map((side) => Math.round(side * this.factor)),
      selected: active && active.role !== "crop" ? {
        kind: active.type, count: active.type === "activeselection" ? active.size() : 1, opacity: active.opacity, fontFamily: active.fontFamily,
        fontSize: Math.round(active.fontSize * (active.scaleX || 1)), bold: active.fontWeight === "bold", textAlign: active.textAlign,
        color: active.type === "textbox" ? active.fill : active.stroke,
      } : null,
    });
  }

  get factor() { return (this.image.naturalWidth || this.image.width) / this.source.width; }

  // View

  layout() {
    const { x, y, w, h } = this.doc.page;
    this.canvas.setDimensions({ width: Math.round(w * this.zoom), height: Math.round(h * this.zoom) });
    this.canvas.setViewportTransform([this.zoom, 0, 0, this.zoom, -x * this.zoom, -y * this.zoom]);
    this.canvas.requestRenderAll();
  }

  setZoom(zoom) {
    this.zoom = Math.min(4, Math.max(0.05, zoom));
    this.layout();
    this.notify();
  }

  fit(width, height) {
    if (this.doc) this.setZoom(Math.min(width / this.doc.page.w, height / this.doc.page.h, 2));
  }

  // Tools

  setTool(tool) {
    this.tool = tool;
    this.canvas.isDrawingMode = tool === "draw";
    if (tool === "draw") {
      this.canvas.freeDrawingBrush ??= new PencilBrush(this.canvas);
      Object.assign(this.canvas.freeDrawingBrush, { color: this.brush.color, width: this.brush.width });
    }
    this.canvas.defaultCursor = tool === "repair" ? "crosshair" : "default";
    this.canvas.selection = tool === "select";
    this.canvas.skipTargetFind = tool === "repair";
    if (tool !== "select" && tool !== "crop") this.canvas.discardActiveObject();
    this.canvas.requestRenderAll();
    this.notify();
  }

  setBrush(values) {
    Object.assign(this.brush, values);
    this.setTool(this.tool);
  }

  // Colour and light

  refilter() {
    this.base.filters = filtersFor(this.doc);
    this.base.applyFilters();
    this.canvas.requestRenderAll();
  }

  setAdjust(values) {
    Object.assign(this.doc.adjust, values);
    if (!this.frame) this.frame = window.requestAnimationFrame(() => { this.frame = null; if (!this.disposed) this.refilter(); });
    this.commitSoon();
  }

  setLook(look) {
    this.doc.look = look;
    this.refilter();
    this.commit();
  }

  /** Stretches the tones so the darkest and lightest parts of the photo use the full range. */
  autoEnhance() {
    const small = scaledCanvas(this.source, 300);
    const { data } = small.getContext("2d").getImageData(0, 0, small.width, small.height);
    const levels = [];
    for (let i = 0; i < data.length; i += 4) levels.push((0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2]) / 255);
    levels.sort((a, b) => a - b);
    const [low, high] = [levels[Math.floor(levels.length * 0.005)], levels[Math.floor(levels.length * 0.995)]];
    const gain = Math.min(1.6, Math.max(1, 0.96 / Math.max(0.1, high - low)));
    const lift = Math.min(0.3, Math.max(-0.3, (0.5 - (low + high) / 2) * gain));
    this.setAdjust({ contrast: Math.round((gain - 1) * 80), brightness: Math.round(lift * 250), vibrance: 12 });
  }

  // Shape

  /** Moves every object with the page when it is turned or mirrored. */
  transformAll(move) {
    this.canvas.discardActiveObject();
    const { x, y, w, h } = this.doc.page;
    const centre = new Point(x + w / 2, y + h / 2);
    this.canvas.getObjects().forEach((object) => { move(object, centre); object.setCoords(); });
    return centre;
  }

  rotate(degrees) {
    const centre = this.transformAll((object, middle) => {
      const place = object.getCenterPoint().rotate(util.degreesToRadians(degrees), middle);
      object.rotate(object.angle + degrees);
      object.setPositionByOrigin(place, "center", "center");
    });
    const { w, h } = this.doc.page;
    this.doc.page = { x: centre.x - h / 2, y: centre.y - w / 2, w: h, h: w };
    this.doc.straighten = 0;
    this.commit();
  }

  flip(axis) {
    this.transformAll((object, middle) => {
      const place = object.getCenterPoint();
      if (axis === "x") place.x = 2 * middle.x - place.x; else place.y = 2 * middle.y - place.y;
      // Text moves with the photo but stays readable.
      if (object.type !== "textbox") {
        object.set(axis === "x" ? "flipX" : "flipY", !object[axis === "x" ? "flipX" : "flipY"]);
        object.rotate(-object.angle);
      }
      object.setPositionByOrigin(place, "center", "center");
    });
    this.doc.straighten = -this.doc.straighten;
    this.canvas.requestRenderAll();
    this.commit();
  }

  /** Turns the photo a little and enlarges it just enough to leave no empty corners. */
  straighten(degrees) {
    const { x, y, w, h } = this.doc.page;
    const cover = (angle) => {
      const turn = Math.abs(util.degreesToRadians(angle));
      return Math.cos(turn) + Math.sin(turn) * Math.max(w / h, h / w);
    };
    const scale = cover(degrees) / cover(this.doc.straighten);
    const by = degrees - this.doc.straighten;
    const centre = new Point(x + w / 2, y + h / 2);
    const place = this.base.getCenterPoint().subtract(centre).scalarMultiply(scale).add(centre).rotate(util.degreesToRadians(by), centre);
    this.base.set({ scaleX: this.base.scaleX * scale, scaleY: this.base.scaleY * scale });
    this.base.rotate(this.base.angle + by);
    this.base.setPositionByOrigin(place, "center", "center");
    this.base.setCoords();
    this.doc.straighten = degrees;
    this.canvas.requestRenderAll();
    this.commitSoon();
  }

  startCrop(ratio = 0) {
    if (this.crop) this.canvas.remove(this.crop);
    const { x, y, w, h } = this.doc.page;
    let [width, height] = [w * 0.9, h * 0.9];
    if (ratio) [width, height] = width / height > ratio ? [height * ratio, height] : [width, width / ratio];
    this.crop = new Rect({
      left: x + w / 2, top: y + h / 2, width, height, originX: "center", originY: "center", fill: "rgba(255,255,255,0.01)", stroke: "#ffffff",
      strokeWidth: 1.5, strokeUniform: true, cornerColor: "#ffffff", cornerStrokeColor: "#1F2A4D", transparentCorners: false, cornerSize: 14,
      lockRotation: true, lockScalingFlip: true, objectCaching: false, role: "crop",
    });
    this.crop.setControlsVisibility({ mtr: false, ml: !ratio, mr: !ratio, mt: !ratio, mb: !ratio });
    this.canvas.uniformScaling = Boolean(ratio);
    this.canvas.add(this.crop);
    this.setTool("crop");
    this.canvas.setActiveObject(this.crop);
    this.notify();
  }

  cropBox() {
    const { crop } = this;
    const [w, h] = [crop.width * crop.scaleX, crop.height * crop.scaleY];
    return { x: crop.left - w / 2, y: crop.top - h / 2, w, h };
  }

  keepCropInside(crop) {
    const { x, y, w, h } = this.doc.page;
    const shrink = Math.min(1, w / (crop.width * crop.scaleX), h / (crop.height * crop.scaleY));
    if (this.canvas.uniformScaling) crop.set({ scaleX: crop.scaleX * shrink, scaleY: crop.scaleY * shrink });
    else crop.set({ scaleX: Math.min(crop.scaleX, w / crop.width), scaleY: Math.min(crop.scaleY, h / crop.height) });
    const [halfW, halfH] = [crop.width * crop.scaleX / 2, crop.height * crop.scaleY / 2];
    crop.set({ left: Math.min(x + w - halfW, Math.max(x + halfW, crop.left)), top: Math.min(y + h - halfH, Math.max(y + halfH, crop.top)) });
    crop.setCoords();
  }

  drawCropShade(ctx) {
    if (!this.crop || ctx !== this.canvas.getContext()) return;
    const box = this.cropBox();
    const { x, y } = this.doc.page;
    const scale = this.zoom * this.canvas.getRetinaScaling();
    ctx.save();
    ctx.setTransform(scale, 0, 0, scale, -x * scale, -y * scale);
    ctx.beginPath();
    ctx.rect(x, y, this.doc.page.w, this.doc.page.h);
    ctx.rect(box.x, box.y, box.w, box.h);
    ctx.fillStyle = "rgba(18,26,51,.6)";
    ctx.fill("evenodd");
    ctx.restore();
  }

  finishCrop(apply) {
    if (!this.crop) return;
    const box = this.cropBox();
    this.canvas.remove(this.crop);
    this.crop = null;
    this.canvas.uniformScaling = true;
    if (apply && box.w > 20 && box.h > 20) {
      this.doc.page = box;
      this.doc.straighten = 0;
    }
    this.setTool("select");
    this.layout();
    this.commit();
  }

  // Repair

  repairAt(point) {
    const { width, height } = this.source;
    const local = point.transform(util.invertTransform(this.base.calcTransformMatrix()));
    const [x, y] = [local.x + width / 2, local.y + height / 2];
    if (x < 0 || y < 0 || x > width || y > height) return;
    const radius = this.brush.repair / this.base.scaleX;
    const element = this.base._originalElement;
    const { data } = element.getContext("2d", { willReadFrequently: true }).getImageData(0, 0, width, height);
    const target = ring(data, width, height, x, y, radius * 1.15).mean;
    // Of the patches around the blemish, take the smoothest one whose colour is closest.
    let best = null;
    for (let i = 0; i < 12; i += 1) {
      const [dx, dy] = [Math.cos(i * Math.PI / 6) * radius * 2.5, Math.sin(i * Math.PI / 6) * radius * 2.5];
      if (x + dx < radius || y + dy < radius || x + dx > width - radius || y + dy > height - radius) continue;
      const [outer, inner] = [1.1, 0.5].map((part) => ring(data, width, height, x + dx, y + dy, radius * part));
      const score = outer.spread + inner.spread + outer.mean.reduce((total, value, c) => total + (value - target[c]) ** 2, 0);
      if (!best || score < best.score) best = { score, dx, dy };
    }
    if (!best) return;
    const repair = { x: x / width, y: y / height, r: radius / width, dx: best.dx / width, dy: best.dy / width };
    this.doc.repairs = [...this.doc.repairs, repair];
    applyRepair(element, repair);
    this.refilter();
    this.commit();
  }

  // Text, shapes and drawing

  add(object) {
    object.set({ ...CENTRED, role: "item", left: this.doc.page.x + this.doc.page.w / 2, top: this.doc.page.y + this.doc.page.h / 2 });
    this.setTool("select");
    this.canvas.add(object);
    this.canvas.setActiveObject(object);
    this.commit();
  }

  addText() {
    const side = Math.min(this.doc.page.w, this.doc.page.h);
    this.add(new Textbox("Your text", { width: this.doc.page.w * 0.6, fontSize: Math.round(side / 10), fontFamily: "Alegreya", fill: "#ffffff", textAlign: "center" }));
  }

  addShape(kind) {
    const side = Math.min(this.doc.page.w, this.doc.page.h) / 3;
    const line = { stroke: this.brush.color, strokeWidth: Math.max(3, Math.round(side / 50)), fill: "transparent", strokeUniform: true };
    if (kind === "line") this.add(new Line([0, 0, side, 0], line));
    else if (kind === "ellipse") this.add(new Ellipse({ rx: side / 2, ry: side / 2, ...line }));
    else this.add(new Rect({ width: side, height: side, ...line }));
  }

  changeSelected(values) {
    const active = this.canvas.getActiveObject();
    if (!active) return;
    const targets = active.type === "activeselection" ? active.getObjects() : [active];
    targets.forEach((object) => {
      const { color, fontSize, ...rest } = values;
      if (color) object.set(object.type === "textbox" ? { fill: color } : { stroke: color });
      if (fontSize) object.set({ fontSize: fontSize / (object.scaleX || 1) });
      object.set(rest);
      object.setCoords();
    });
    this.canvas.requestRenderAll();
    this.commitSoon();
  }

  arrange(action) {
    const active = this.canvas.getActiveObject();
    if (!active || active.role === "crop") return;
    if (action === "delete") {
      const targets = active.type === "activeselection" ? active.getObjects() : [active];
      this.canvas.discardActiveObject();
      this.canvas.remove(...targets);
    } else if (action === "front") this.canvas.bringObjectToFront(active);
    else { this.canvas.sendObjectToBack(active); this.canvas.sendObjectToBack(this.base); }
    this.commit();
  }

  /** Repeats every step on the original file, at its full size. */
  async export(type = "image/jpeg") {
    if (this.crop) this.finishCrop(false);
    this.canvas.getActiveObject()?.exitEditing?.();
    this.commit();
    const state = this.history[this.position];
    const doc = JSON.parse(state);
    const canvas = new StaticCanvas(null, { width: doc.page.w, height: doc.page.h, backgroundColor: type === "image/png" ? "" : "#ffffff", enableRetinaScaling: false, renderOnAddRemove: false });
    canvas.add(...await buildObjects(doc, bake(this.image, doc.repairs)));
    canvas.setViewportTransform([1, 0, 0, 1, -doc.page.x, -doc.page.y]);
    const output = canvas.toCanvasElement(this.factor);
    const [file, preview] = [await canvasBlob(output, type), await makePreview(output)];
    await canvas.dispose();
    return { file, preview, layoutJson: state };
  }

  markSaved(state) {
    this.savedAt = state;
    this.notify();
  }

  dispose() {
    this.disposed = true;
    window.clearTimeout(this.timer);
    return this.canvas.dispose();
  }
}
