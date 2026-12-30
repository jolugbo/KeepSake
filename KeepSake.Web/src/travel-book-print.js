import { cache, Color, StaticCanvas } from "fabric";
import { CmykJpegEncoder } from "./cmyk-jpeg.js";
import { PdfFile, box, num } from "./pdf-file.js";
import { openCmykConverter } from "./print-color.js";
import { PRINT_SPEC } from "./print-spec.js";

/*
 * Builds the print PDF of a Travel Book from its saved page designs, in the browser:
 * - frames, shapes and backgrounds are vectors;
 * - text is a one-bit picture at spec.textDpi in a single ink colour, so it looks exactly as in the editor;
 * - photos keep their own pixels, as CMYK JPEGs;
 * - whatever touches the edge of a page continues into the bleed.
 */

// The size of a page in the editor. The page keeps its proportions and covers the whole trim size.
const PAGE_WIDTH = 794;
const PAGE_HEIGHT = 1140;
const POINTS_PER_INCH = 72;
const POINTS_PER_MM = 72 / 25.4;
const BAND_PIXELS = 4_000_000;
const COLOUR_PICTURE_DPI = 600;
const PHOTO_PROMPT = "Add a photo from your trip";
const EMPTY_PAGE = JSON.stringify({ version: "7.4.0", objects: [], background: "#ffffff" });

const pause = () => new Promise((resolve) => { setTimeout(resolve); });
const isText = (object) => ["textbox", "i-text", "text"].includes(object.type);
const matrixText = (matrix) => `${matrix.map(num).join(" ")} cm`;
/** The matrix that applies `inner` first and `outer` after it. */
const combine = (outer, inner) => [
  outer[0] * inner[0] + outer[2] * inner[1], outer[1] * inner[0] + outer[3] * inner[1],
  outer[0] * inner[2] + outer[2] * inner[3], outer[1] * inner[2] + outer[3] * inner[3],
  outer[0] * inner[4] + outer[2] * inner[5] + outer[4], outer[1] * inner[4] + outer[3] * inner[5] + outer[5],
];

function layoutFor(spec) {
  const bleed = spec.bleedMm * POINTS_PER_MM;
  const trimWidth = spec.trimWidthIn * POINTS_PER_INCH;
  const trimHeight = spec.trimHeightIn * POINTS_PER_INCH;
  const scale = Math.max(trimWidth / PAGE_WIDTH, trimHeight / PAGE_HEIGHT);
  const left = bleed + (trimWidth - PAGE_WIDTH * scale) / 2;
  const top = bleed + trimHeight - (trimHeight - PAGE_HEIGHT * scale) / 2;
  const media = [0, 0, trimWidth + 2 * bleed, trimHeight + 2 * bleed];
  const trim = [bleed, bleed, bleed + trimWidth, bleed + trimHeight];
  const toEditor = ([x0, y0, x1, y1]) => ({ left: (x0 - left) / scale, top: (top - y1) / scale, right: (x1 - left) / scale, bottom: (top - y0) / scale });
  return { scale, media, trim, matrix: [scale, 0, 0, -scale, left, top], mediaArea: toEditor(media), trimArea: toEditor(trim), unitsPerMm: POINTS_PER_MM / scale };
}

async function loadFonts() {
  const faces = ["400", "700"].flatMap((weight) => ["Alegreya", "Fira Sans"].map((family) => `${weight} 40px "${family}"`));
  const loaded = await Promise.all(faces.map((face) => document.fonts.load(face)));
  if (loaded.some((fonts) => fonts.length === 0)) throw new Error("The book's fonts could not be loaded. Reload the page and try again.");
  // Fabric remembers letter widths. Forget any it measured before the fonts were there.
  cache.clearFontCache();
}

/** Calls `use(pixels, firstRow, rows)` for a picture of any size, one band at a time, so memory use stays small. */
async function eachBand(width, height, draw, use) {
  const bandRows = Math.max(8, Math.floor(BAND_PIXELS / width / 8) * 8);
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = Math.min(bandRows, height);
  const context = canvas.getContext("2d", { willReadFrequently: true });
  for (let first = 0; first < height; first += bandRows) {
    const rows = Math.min(bandRows, height - first);
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.clearRect(0, 0, width, canvas.height);
    context.translate(0, -first);
    draw(context);
    if (use(context.getImageData(0, 0, width, rows).data, first, rows) === false) return false;
    await pause();
  }
  canvas.width = 0;
  return true;
}

class PageBuilder {
  constructor(book, pageNumber) {
    this.book = book;
    this.pageNumber = pageNumber;
    this.resources = { XObject: new Map(), ExtGState: new Map() };
    /** Every drawing step in order. `art` marks photos and shapes at the edge of the page, which continue into the bleed. */
    this.steps = [];
  }

  use(kind, prefix, id) {
    const name = `${prefix}${id}`;
    this.resources[kind].set(name, `${id} 0 R`);
    return `/${name}`;
  }

  resourceText() {
    return `<< ${Object.entries(this.resources).map(([kind, items]) => `/${kind} << ${[...items].map(([name, value]) => `/${name} ${value}`).join(" ")} >>`).join(" ")} >>`;
  }

  opacity(alpha) {
    if (alpha >= 1) return "";
    const { pdf, states } = this.book;
    const key = num(alpha);
    if (!states.has(key)) states.set(key, pdf.object(`<< /Type /ExtGState /ca ${key} /CA ${key} >>`));
    return `${this.use("ExtGState", "G", states.get(key))} gs `;
  }

  ink(color, operator) {
    return `${this.book.converter.color(color).map(num).join(" ")} ${operator} `;
  }

  /** True when a flat colour can be used. Gradients and patterns are drawn as pictures instead. */
  static isFlat = (paint) => !paint || typeof paint === "string";

  async add(object) {
    if (!object.visible || object.opacity === 0) return;
    object.objectCaching = false;
    const plain = !object.shadow && !object.clipPath && PageBuilder.isFlat(object.fill) && PageBuilder.isFlat(object.stroke);
    if (plain && object.type === "image" && !(object.stroke && object.strokeWidth)) await this.addPhoto(object);
    else if (plain && object.type === "rect" && !object.rx && !object.ry) this.addShape(object, `${num(-object.width / 2)} ${num(-object.height / 2)} ${num(object.width)} ${num(object.height)} re`);
    else if (plain && object.type === "circle" && object.endAngle - object.startAngle === 360) this.addShape(object, circlePath(object.radius));
    else if (!(plain && isText(object) && !object.stroke && await this.addText(object))) await this.addColourPicture(object);
  }

  /** True when the object reaches the outer strip of the page that the bleed mirrors. */
  atEdge(object) {
    const { trimArea, layout, spec } = this.book;
    const strip = spec.bleedMm * layout.unitsPerMm;
    const bounds = object.getBoundingRect();
    return bounds.left < trimArea.left + strip || bounds.left + bounds.width > trimArea.right - strip
      || bounds.top < trimArea.top + strip || bounds.top + bounds.height > trimArea.bottom - strip;
  }

  addShape(object, path) {
    const matrix = matrixText(combine(this.book.layout.matrix, object.calcTransformMatrix()));
    const paint = (value, before, operator) => {
      if (!value || value === "transparent") return;
      const [red, green, blue, alpha] = new Color(value).getSource();
      if (alpha > 0) this.steps.push({ art: this.atEdge(object), content: `q ${this.opacity(alpha * object.opacity)}${matrix} ${before([red, green, blue])}${path} ${operator} Q` });
    };
    const dashes = object.strokeDashArray?.length ? `[${object.strokeDashArray.map(num).join(" ")}] 0 d ` : "";
    paint(object.fill, (color) => this.ink(color, "k"), "f");
    if (object.strokeWidth) paint(object.stroke, (color) => `${this.ink(color, "K")}${num(object.strokeWidth)} w ${dashes}`, "S");
  }

  async addPhoto(object) {
    const { layout, spec, photos, checks } = this.book;
    const matrix = combine(layout.matrix, object.calcTransformMatrix());
    const across = Math.hypot(matrix[0], matrix[1]);
    const down = Math.hypot(matrix[2], matrix[3]);
    const dpi = POINTS_PER_INCH / Math.max(across, down);
    const shrink = Math.min(1, spec.maxPhotoDpi / (POINTS_PER_INCH / Math.min(across, down)));
    const width = Math.max(1, Math.round(object.width * shrink));
    const height = Math.max(1, Math.round(object.height * shrink));
    const element = object.getElement();
    const key = [object.getSrc(), object.cropX, object.cropY, object.width, object.height, width, height, JSON.stringify(object.filters)].join("|");
    if (!photos.has(key)) {
      photos.set(key, await this.colourPicture(width, height, (context) => {
        context.imageSmoothingQuality = "high";
        context.scale(width / object.width, height / object.height);
        context.drawImage(element, -object.cropX, -object.cropY);
      }));
    }
    if (dpi < spec.minPhotoDpi) checks.push({ page: this.pageNumber, text: `A photo prints at ${Math.round(dpi)} dpi and may look soft. A larger original or a smaller size on the page helps.` });
    this.steps.push({ art: this.atEdge(object), content: `q ${this.opacity(object.opacity)}${matrixText(combine(matrix, [object.width, 0, 0, -object.height, -object.width / 2, object.height / 2]))} ${this.use("XObject", "I", photos.get(key))} Do Q` });
  }

  /** Writes a picture as a CMYK JPEG, with its transparency beside it when it has any. */
  async colourPicture(width, height, draw) {
    const { pdf, converter, spec } = this.book;
    const encoder = new CmykJpegEncoder(width, height, spec.photoQuality);
    const masks = [];
    let transparent = false;
    await eachBand(width, height, draw, (rgba, _, rows) => {
      const mask = new Uint8Array(width * rows);
      for (let i = 0; i < mask.length; i += 1) {
        mask[i] = rgba[i * 4 + 3];
        if (mask[i] < 255) transparent = true;
      }
      masks.push(new Blob([mask]));
      encoder.add(converter.pixels(rgba), rows);
    });
    const size = `/Type /XObject /Subtype /Image /Width ${width} /Height ${height} /BitsPerComponent 8`;
    const maskId = transparent ? await pdf.compressed(`${size} /ColorSpace /DeviceGray`, masks) : 0;
    return pdf.stream(`${size} /ColorSpace /DeviceCMYK /Filter /DCTDecode /DecodeParms << /ColorTransform 0 >>${maskId ? ` /SMask ${maskId} 0 R` : ""}`, encoder.finish());
  }

  /** The part of the page an object can paint, on a pixel grid of the given resolution. Null when it is outside the page. */
  pixelArea(object, dpi) {
    const { mediaArea, layout } = this.book;
    const bounds = object.getBoundingRect();
    // Letters can reach outside their line, and a stroke outside its shape.
    const spare = isText(object) ? object.fontSize * Math.max(...object.calcTransformMatrix().slice(0, 4).map(Math.abs)) : 2;
    const left = Math.max(mediaArea.left, bounds.left - spare);
    const top = Math.max(mediaArea.top, bounds.top - spare);
    const pixels = (dpi / POINTS_PER_INCH) * layout.scale;
    const width = Math.ceil((Math.min(mediaArea.right, bounds.left + bounds.width + spare) - left) * pixels);
    const height = Math.ceil((Math.min(mediaArea.bottom, bounds.top + bounds.height + spare) - top) * pixels);
    if (width <= 0 || height <= 0) return null;
    return {
      width, height, left, top, pixels,
      matrix: matrixText(combine(layout.matrix, [width / pixels, 0, 0, -height / pixels, left, top + height / pixels])),
      draw: (context) => {
        const { opacity } = object;
        context.scale(pixels, pixels);
        context.translate(-left, -top);
        object.opacity = 1;
        object.render(context);
        object.opacity = opacity;
      },
    };
  }

  /** Draws text as a one-bit picture in one ink colour. Returns false when it has more colours, such as an emoji. */
  async addText(object) {
    const { pdf, spec, checks, layout } = this.book;
    const area = this.pixelArea(object, spec.textDpi);
    if (!area || !object.text.trim()) return true;
    const [red, green, blue, alpha] = new Color(object.fill || "#000000").getSource();
    if (alpha < 1) return false;
    const rowBytes = Math.ceil(area.width / 8);
    const bands = [];
    const inked = { left: Infinity, top: Infinity, right: -1, bottom: -1 };
    const oneColour = await eachBand(area.width, area.height, area.draw, (rgba, first, rows) => {
      const bits = new Uint8Array(rowBytes * rows);
      for (let y = 0, i = 0; y < rows; y += 1) {
        for (let x = 0; x < area.width; x += 1, i += 4) {
          if (rgba[i + 3] < 128) continue;
          if (Math.abs(rgba[i] - red) > 6 || Math.abs(rgba[i + 1] - green) > 6 || Math.abs(rgba[i + 2] - blue) > 6) return false;
          bits[y * rowBytes + (x >> 3)] |= 128 >> (x & 7);
          if (x < inked.left) inked.left = x;
          if (x > inked.right) inked.right = x;
          if (first + y < inked.top) inked.top = first + y;
          inked.bottom = first + y;
        }
      }
      bands.push(new Blob([bits]));
      return true;
    });
    if (!oneColour) return false;
    if (inked.right < 0) return true;
    const margin = spec.safeMarginMm * layout.unitsPerMm;
    const { trimArea } = this.book;
    if (area.left + inked.left / area.pixels < trimArea.left + margin || area.left + (inked.right + 1) / area.pixels > trimArea.right - margin
      || area.top + inked.top / area.pixels < trimArea.top + margin || area.top + (inked.bottom + 1) / area.pixels > trimArea.bottom - margin) {
      checks.push({ page: this.pageNumber, text: `The text “${shorten(object.text)}” is closer than ${spec.safeMarginMm} mm to the edge and may be cut off.` });
    }
    const id = await pdf.compressed(`/Type /XObject /Subtype /Image /Width ${area.width} /Height ${area.height} /ImageMask true /BitsPerComponent 1 /Decode [1 0]`, bands);
    this.steps.push({ art: false, content: `q ${this.opacity(object.opacity)}${this.ink([red, green, blue], "k")}${area.matrix} ${this.use("XObject", "I", id)} Do Q` });
    return true;
  }

  /** For the few things that are not a photo, a plain shape or text in one colour. */
  async addColourPicture(object) {
    const area = this.pixelArea(object, COLOUR_PICTURE_DPI);
    if (!area) return;
    const id = await this.colourPicture(area.width, area.height, area.draw);
    this.steps.push({ art: !isText(object) && this.atEdge(object), content: `q ${this.opacity(object.opacity)}${area.matrix} ${this.use("XObject", "I", id)} Do Q` });
  }

  /** Finishes the page and returns the id of its page object. */
  async finish(background, pagesId) {
    const { pdf, layout } = this.book;
    const { media, trim } = layout;
    const [red, green, blue, alpha] = new Color(background || "#ffffff").getSource();
    const content = [];
    if (alpha > 0) content.push(`q ${this.opacity(alpha)}${this.ink([red, green, blue], "k")}${media.map(num).join(" ")} re f Q`);
    const art = this.steps.filter((step) => step.art);
    if (art.length && media[2] > trim[2]) {
      // A photo that stops exactly at the edge has nothing to show in the bleed. Mirror the page's art around the
      // trim edges first, so the bleed is filled whatever the design does. The real design is drawn over it.
      const id = await pdf.compressed(`/Type /XObject /Subtype /Form /BBox ${box(trim)} /Resources ${this.resourceText()}`, [art.map((step) => step.content).join("\n")]);
      const name = this.use("XObject", "F", id);
      const across = [[1, 0], [-1, 2 * trim[0]], [-1, 2 * trim[2]]];
      const down = [[1, 0], [-1, 2 * trim[1]], [-1, 2 * trim[3]]];
      for (const [a, e] of across) for (const [d, f] of down) if (a < 0 || d < 0) content.push(`q ${matrixText([a, 0, 0, d, e, f])} ${name} Do Q`);
    }
    content.push(...this.steps.map((step) => step.content));
    const contentId = await pdf.compressed("", [content.join("\n")]);
    return pdf.object(`<< /Type /Page /Parent ${pagesId} 0 R /MediaBox ${box(media)} /BleedBox ${box(media)} /TrimBox ${box(trim)} /Group << /Type /Group /S /Transparency /CS /DeviceCMYK >> /Resources ${this.resourceText()} /Contents ${contentId} 0 R >>`);
  }
}

function circlePath(radius) {
  const r = num(radius), h = num(radius * 0.5522848);
  return `${r} 0 m ${r} ${h} ${h} ${r} 0 ${r} c -${h} ${r} -${r} ${h} -${r} 0 c -${r} -${h} -${h} -${r} 0 -${r} c ${h} -${r} ${r} -${h} ${r} 0 c h`;
}

/** True for the template's photo prompt, unless a photo lies over it. */
function showsPhotoPrompt(object, above) {
  if (!isText(object) || object.text.trim() !== PHOTO_PROMPT) return false;
  const center = object.getCenterPoint();
  return !above.some((other) => other.type === "image" && other.containsPoint(center));
}

const shorten = (text) => {
  const line = text.trim().replace(/\s+/g, " ");
  return line.length > 40 ? `${line.slice(0, 39)}…` : line;
};

/**
 * @returns the PDF as a Blob, and `checks`: what a person should look at before printing, as { page, text }.
 * @throws when a page or photo cannot be read. A print file is never made with something missing.
 */
export async function buildPrintPdf({ title, pageCount, pages }, { spec = PRINT_SPEC, onProgress = () => {} } = {}) {
  onProgress("Getting ready…");
  const [converter] = await Promise.all([openCmykConverter(spec.profile.file), loadFonts()]);
  try {
    const layout = layoutFor(spec);
    const book = { pdf: new PdfFile(), converter, spec, layout, mediaArea: layout.mediaArea, trimArea: layout.trimArea, photos: new Map(), states: new Map(), checks: [] };
    const pagesId = book.pdf.reserve();
    const pageIds = [];
    for (let number = 1; number <= pageCount; number += 1) {
      onProgress(`Page ${number} of ${pageCount}…`);
      const canvas = new StaticCanvas(document.createElement("canvas"), { width: PAGE_WIDTH, height: PAGE_HEIGHT, enableRetinaScaling: false, renderOnAddRemove: false });
      try {
        // Fabric leaves out what it cannot load without a word, so stop here instead of printing a page with a gap.
        await canvas.loadFromJSON(pages.find((page) => page.pageNumber === number)?.layoutJson || EMPTY_PAGE, (saved, object, problem) => {
          if (problem) throw new Error(saved.src ? `A photo on page ${number} could not be loaded, so no print file was made. Try again. If it happens again, reopen the book so the customer can replace the photo.` : `Page ${number} could not be read.`);
        });
        const builder = new PageBuilder(book, number);
        const objects = canvas.getObjects();
        for (const object of objects) await builder.add(object);
        if (objects.some((object, index) => showsPhotoPrompt(object, objects.slice(index + 1)))) {
          book.checks.push({ page: number, text: `The template's text “${PHOTO_PROMPT}” is still on the page and will be printed.` });
        }
        if (!builder.steps.length) book.checks.push({ page: number, text: "This page is blank." });
        pageIds.push(await builder.finish(canvas.backgroundColor, pagesId));
      } finally { await canvas.dispose(); }
    }
    const blob = await book.pdf.finish({ title, creator: "DearMemory Travel Book Studio", pagesId, pages: pageIds, profile: converter.profile, spec: spec.profile });
    return { blob, checks: book.checks };
  } finally { converter.close(); }
}

/** Builds the print PDF and saves it on this computer. Returns the checks. */
export async function downloadPrintPdf(book, options) {
  const { blob, checks } = await buildPrintPdf(book, options);
  const link = document.createElement("a");
  link.href = URL.createObjectURL(blob);
  link.download = `${[book.orderNumber, book.title].filter(Boolean).join(" ").replace(/[^\p{L}\p{N}]+/gu, "-").replace(/^-|-$/g, "") || "travel-book"}-print-CMYK.pdf`;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  return checks;
}
