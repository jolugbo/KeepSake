/**
 * Reads the photos and the text next to them out of a Word document (.docx), in the browser.
 * The result is a suggestion: the customer checks which request belongs to which photo before anything is sent.
 */
const MAX_PART_BYTES = 50 * 1024 * 1024;
const MAX_TEXT_BYTES = 20 * 1024 * 1024;
export const MAX_NOTE = 1000;
export const MAX_GENERAL = 4000;
const NOT_WORD = "This is not a Word document we can read. Save it as .docx and try again.";

async function readZip(file) {
  const tail = new DataView(await file.slice(Math.max(0, file.size - 65557)).arrayBuffer());
  let end = tail.byteLength - 22;
  while (end >= 0 && tail.getUint32(end, true) !== 0x06054b50) end -= 1;
  if (end < 0) throw new Error(NOT_WORD);
  const [size, start] = [tail.getUint32(end + 12, true), tail.getUint32(end + 16, true)];
  const list = new DataView(await file.slice(start, start + size).arrayBuffer());
  const parts = new Map();
  for (let at = 0; at + 46 <= list.byteLength && list.getUint32(at, true) === 0x02014b50;) {
    const nameLength = list.getUint16(at + 28, true);
    const name = new TextDecoder().decode(new Uint8Array(list.buffer, at + 46, nameLength));
    parts.set(name.toLowerCase(), { method: list.getUint16(at + 10, true), packed: list.getUint32(at + 20, true), size: list.getUint32(at + 24, true), offset: list.getUint32(at + 42, true) });
    at += 46 + nameLength + list.getUint16(at + 30, true) + list.getUint16(at + 32, true);
  }
  return {
    has: (name) => parts.has(name.toLowerCase()),
    async read(name, limit) {
      const part = parts.get(name.toLowerCase());
      if (!part || part.size > limit || ![0, 8].includes(part.method)) return null;
      const header = new DataView(await file.slice(part.offset, part.offset + 30).arrayBuffer());
      const from = part.offset + 30 + header.getUint16(26, true) + header.getUint16(28, true);
      const packed = file.slice(from, from + part.packed);
      return new Response(part.method === 8 ? packed.stream().pipeThrough(new DecompressionStream("deflate-raw")) : packed).blob();
    },
  };
}

async function readXml(zip, name) {
  const blob = await zip.read(name, MAX_TEXT_BYTES);
  if (!blob) return null;
  const xml = new DOMParser().parseFromString(await blob.text(), "application/xml");
  return xml.querySelector("parsererror") ? null : xml;
}

const all = (node, name) => [...node.getElementsByTagNameNS("*", name)];
const attribute = (node, name) => [...node.attributes].find((item) => item.localName === name)?.value;
const tidy = (text) => text.replace(/[ \t\u00a0]+/g, " ").replace(/ *\n */g, "\n").replace(/\n{3,}/g, "\n\n").trim();
const join = (texts) => tidy(texts.filter(Boolean).join("\n"));

/** The text and pictures inside one element, in order. Word comments count as text where they are attached. */
function collect(node, comments, found = { images: [], text: "" }) {
  for (const child of node.children) {
    const name = child.localName;
    // Fallback repeats a drawing for old versions of Word. Deleted text is not part of the document any more.
    if (["Fallback", "del", "moveFrom"].includes(name)) continue;
    if (name === "t") found.text += child.textContent;
    else if (name === "tab") found.text += " ";
    else if (name === "br" || name === "cr") found.text += "\n";
    else if (name === "blip") found.images.push(attribute(child, "embed") || "");
    else if (name === "imagedata") found.images.push(attribute(child, "id") || "");
    else if (name === "commentReference") found.text += `\n${comments.get(attribute(child, "id")) || ""}\n`;
    else collect(child, comments, found);
    if (name === "p") found.text += "\n";
  }
  return found;
}

/** Splits the document into paragraphs and table rows. In a row, a picture without text in its own cell gets the text beside it. */
function readUnits(node, comments, units = []) {
  for (const child of node.children) {
    const name = child.localName;
    if (name === "p") {
      const { images, text } = collect(child, comments);
      units.push({ images, text: tidy(text) });
    } else if (name === "tr") {
      const cells = all(child, "tc").filter((cell) => cell.parentNode === child || cell.parentNode.localName === "sdtContent").map((cell) => collect(cell, comments));
      const beside = join(cells.filter((cell) => !cell.images.length).map((cell) => tidy(cell.text)));
      const withImages = cells.filter((cell) => cell.images.length);
      if (!withImages.length) units.push({ images: [], text: beside, row: true });
      for (const cell of withImages) units.push({ images: cell.images, text: tidy(cell.text) || beside, row: true });
    } else if (!["Fallback", "del", "moveFrom", "sectPr"].includes(name)) readUnits(child, comments, units);
  }
  return units;
}

/**
 * Decides which text belongs to which picture. Text normally follows its picture. When the document starts with text and ends
 * with a picture, the text comes first instead. Pictures with nothing between them share the text. The rest is general.
 */
export function pairUnits(units) {
  const used = units.filter((unit) => unit.images.length || unit.text);
  const pictures = used.filter((unit) => unit.images.length);
  const loose = (unit) => !unit.images.length && !unit.row;
  const textFirst = pictures.some((unit) => !unit.text) && loose(used[0]) && used.at(-1).images.length > 0 && !used.at(-1).text;
  const order = textFirst ? [...used].reverse() : used;
  const general = [];
  const notes = new Map(pictures.map((unit) => [unit, unit.text ? [unit.text] : []]));
  let group = [];
  let open = false;
  for (const unit of order) {
    if (unit.images.length) {
      group = open && !unit.text && group.every((item) => !item.text) ? [...group, unit] : [unit];
      open = true;
    } else {
      open = false;
      if (group.length && !unit.row && !group.some((item) => item.row)) for (const item of group) notes.get(item).push(unit.text);
      else general.push(unit.text);
    }
  }
  const inOrder = (texts) => join(textFirst ? [...texts].reverse() : texts);
  return { general: inOrder(general), photos: pictures.flatMap((unit) => unit.images.map((image) => ({ image, note: inOrder(notes.get(unit)) }))) };
}

const TYPES = { jpg: "image/jpeg", jpeg: "image/jpeg", png: "image/png", webp: "image/webp", gif: "image/gif", bmp: "image/bmp" };

/** Returns the pictures as files with their requests, the text that belongs to no picture, and how many pictures could not be read. */
export async function readWordDocument(file) {
  if (/\.(doc|dot|rtf|odt|pages)$/i.test(file.name)) throw new Error("We can only read .docx files. Open this document in Word, save it as “Word Document (.docx)”, and upload that.");
  const zip = await readZip(file);
  const body = zip.has("word/document.xml") && await readXml(zip, "word/document.xml");
  if (!body) throw new Error(NOT_WORD);
  const links = new Map(all(await readXml(zip, "word/_rels/document.xml.rels") || body, "Relationship")
    .filter((item) => attribute(item, "TargetMode") !== "External").map((item) => [attribute(item, "Id"), attribute(item, "Target")]));
  const notes = await readXml(zip, "word/comments.xml");
  const comments = new Map(notes ? all(notes, "comment").map((item) => [attribute(item, "id"), tidy(collect(item, new Map()).text)]) : []);
  const { general, photos } = pairUnits(readUnits(body.documentElement, comments));

  const title = file.name.replace(/\.\w+$/, "");
  const found = new Map();
  let skipped = 0;
  for (const { image, note } of photos) {
    const target = links.get(image);
    const path = target && (target.startsWith("/") ? target.slice(1) : `word/${target}`);
    const extension = path?.split(".").pop().toLowerCase();
    // The same picture used twice becomes one photo with both requests.
    if (found.has(path)) { const earlier = found.get(path); if (!earlier.note.includes(note)) earlier.note = join([earlier.note, note]); continue; }
    const blob = TYPES[extension] ? await zip.read(path, MAX_PART_BYTES) : null;
    if (!blob) { skipped += 1; continue; }
    found.set(path, { file: new File([blob], `${title} photo ${found.size + 1}.${extension}`, { type: TYPES[extension] }), note });
  }
  return { general: general.slice(0, MAX_GENERAL), photos: [...found.values()].map((photo) => ({ ...photo, note: photo.note.slice(0, MAX_NOTE) })), skipped };
}
