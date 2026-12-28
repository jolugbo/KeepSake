import { StaticCanvas } from "fabric";
import { jsPDF } from "jspdf";

const WIDTH = 794;
const HEIGHT = 1140;
const TRIM_WIDTH_MM = 8.25 * 25.4;
const TRIM_HEIGHT_MM = 11.85 * 25.4;
const EMPTY_PAGE = JSON.stringify({ version: "7.4.0", objects: [], background: "#ffffff" });

export async function downloadTravelBookPdf({ title, pageCount, pages }) {
  const pdf = new jsPDF({ orientation: "portrait", unit: "mm", format: [TRIM_WIDTH_MM, TRIM_HEIGHT_MM], compress: true });
  pdf.setProperties({
    title,
    subject: "DearMemory Travel Book · trim 8.25 × 11.85 inches · portrait · 1 mm bleed and safe margin",
    creator: "DearMemory Travel Book Studio (RGB raster PDF; requires printer prepress review)",
    keywords: "DearMemory, 8.25 x 11.85 inches, 1 mm bleed, safe margin, CMYK prepress required, 1200 dpi artwork required",
  });
  for (let index = 0; index < pageCount; index += 1) {
    const canvasElement = document.createElement("canvas");
    const canvas = new StaticCanvas(canvasElement, { width: WIDTH, height: HEIGHT, enableRetinaScaling: false });
    await canvas.loadFromJSON(pages.find((page) => page.pageNumber === index + 1)?.layoutJson || EMPTY_PAGE);
    canvas.setDimensions({ width: WIDTH, height: HEIGHT });
    canvas.renderAll();
    const image = canvas.toDataURL({ format: "jpeg", quality: 0.9, multiplier: 3.125 });
    if (index > 0) pdf.addPage([TRIM_WIDTH_MM, TRIM_HEIGHT_MM], "portrait");
    pdf.addImage(image, "JPEG", 0, 0, TRIM_WIDTH_MM, TRIM_HEIGHT_MM, undefined, "FAST");
    await canvas.dispose();
  }
  const safeTitle = title.trim().replace(/[^a-z0-9]+/gi, "-").replace(/^-|-$/g, "") || "travel-book";
  pdf.save(`${safeTitle}.pdf`);
}
