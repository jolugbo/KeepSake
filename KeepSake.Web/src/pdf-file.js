/** The low-level part of the print PDF: numbered objects, streams, the page list and the PDF/X-4 information. */
const latin = (text) => Uint8Array.from(text, (character) => character.charCodeAt(0));
const xml = (text) => text.replace(/[&<>]/g, (character) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;" })[character]);
const hexText = (text) => `<FEFF${Array.from({ length: text.length }, (_, i) => text.charCodeAt(i).toString(16).padStart(4, "0")).join("").toUpperCase()}>`;
export const num = (value) => String(Number(value.toFixed(5)));
export const box = (values) => `[${values.map(num).join(" ")}]`;

function deflate(parts) {
  return new Response(new Blob(parts).stream().pipeThrough(new CompressionStream("deflate"))).blob();
}

export class PdfFile {
  constructor() {
    this.parts = [];
    this.length = 0;
    this.offsets = [];
    this.append(latin("%PDF-1.6\n%\xE2\xE3\xCF\xD3\n"));
  }

  append(part) {
    this.parts.push(part);
    this.length += part.size ?? part.length;
  }

  reserve() {
    this.offsets.push(0);
    return this.offsets.length;
  }

  object(body, id = this.reserve()) {
    this.offsets[id - 1] = this.length;
    this.append(latin(`${id} 0 obj\n${body}\nendobj\n`));
    return id;
  }

  /** Adds a stream. `data` is a Blob or a byte array that is already encoded as `entries` says. */
  stream(entries, data) {
    const id = this.reserve();
    this.offsets[id - 1] = this.length;
    this.append(latin(`${id} 0 obj\n<< ${entries} /Length ${data.size ?? data.length} >>\nstream\n`));
    this.append(data);
    this.append(latin("\nendstream\nendobj\n"));
    return id;
  }

  async compressed(entries, parts) {
    return this.stream(`${entries} /Filter /FlateDecode`, await deflate(parts));
  }

  /** Closes the file. `pages` are the ids of finished page objects whose parent is `pagesId`. */
  async finish({ title, creator, pagesId, pages, profile, spec }) {
    const now = new Date();
    const iso = `${now.toISOString().slice(0, 19)}Z`;
    const pdfDate = `(D:${iso.replace(/[-:TZ]/g, "")}Z)`;
    const fileId = crypto.randomUUID();
    this.object(`<< /Type /Pages /Count ${pages.length} /Kids [${pages.map((id) => `${id} 0 R`).join(" ")}] >>`, pagesId);
    const profileId = await this.compressed("/N 4", [profile]);
    const metadataId = this.stream("/Type /Metadata /Subtype /XML", new TextEncoder().encode(`<?xpacket begin="\uFEFF" id="W5M0MpCehiHzreSzNTczkc9d"?>
<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about=""
 xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:xmpMM="http://ns.adobe.com/xap/1.0/mm/"
 xmlns:pdf="http://ns.adobe.com/pdf/1.3/" xmlns:pdfxid="http://www.npes.org/pdfx/ns/id/">
<dc:format>application/pdf</dc:format><dc:title><rdf:Alt><rdf:li xml:lang="x-default">${xml(title)}</rdf:li></rdf:Alt></dc:title>
<xmp:CreatorTool>${xml(creator)}</xmp:CreatorTool><xmp:CreateDate>${iso}</xmp:CreateDate><xmp:ModifyDate>${iso}</xmp:ModifyDate><xmp:MetadataDate>${iso}</xmp:MetadataDate>
<xmpMM:DocumentID>uuid:${fileId}</xmpMM:DocumentID><xmpMM:VersionID>1</xmpMM:VersionID><xmpMM:RenditionClass>default</xmpMM:RenditionClass>
<pdf:Producer>${xml(creator)}</pdf:Producer><pdf:Trapped>False</pdf:Trapped><pdfxid:GTS_PDFXVersion>PDF/X-4</pdfxid:GTS_PDFXVersion>
</rdf:Description></rdf:RDF></x:xmpmeta>
<?xpacket end="w"?>`));
    const intentId = this.object(`<< /Type /OutputIntent /S /GTS_PDFX /OutputConditionIdentifier (${spec.condition}) /RegistryName (http://www.color.org) /Info (${spec.description.replace(/[\\()]/g, "\\$&")}) /DestOutputProfile ${profileId} 0 R >>`);
    const infoId = this.object(`<< /Title ${hexText(title)} /Creator ${hexText(creator)} /Producer ${hexText(creator)} /CreationDate ${pdfDate} /ModDate ${pdfDate} /Trapped /False >>`);
    const rootId = this.object(`<< /Type /Catalog /Pages ${pagesId} 0 R /Metadata ${metadataId} 0 R /OutputIntents [${intentId} 0 R] >>`);
    const start = this.length;
    const id = `<${fileId.replace(/-/g, "")}>`;
    this.append(latin(`xref\n0 ${this.offsets.length + 1}\n0000000000 65535 f \n${this.offsets.map((offset) => `${String(offset).padStart(10, "0")} 00000 n \n`).join("")}trailer\n<< /Size ${this.offsets.length + 1} /Root ${rootId} 0 R /Info ${infoId} 0 R /ID [${id} ${id}] >>\nstartxref\n${start}\n%%EOF\n`));
    return new Blob(this.parts, { type: "application/pdf" });
  }
}
