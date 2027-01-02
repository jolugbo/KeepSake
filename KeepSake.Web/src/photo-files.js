import { apiRequest, saveFile } from "./session.js";

const PREVIEW_SIDE = 640;
const PRINT_DPI = 300;

export const photoPath = (photo, version) => `/api/v1/photos/${photo.id}/file?version=${version}`;
export const photoBlob = (photo, version) => apiRequest(photoPath(photo, version), { blob: true });

export const downloadPhoto = async (photo, version) => saveFile(await photoBlob(photo, version),
  version === "edited" ? photo.fileName.replace(/(\.\w+)?$/, "-edited$1") : photo.fileName);

/** Under 1200 × 1800 pixels a photo cannot fill even a 10 × 15 cm print at 300 dpi. */
export const isSmall = ({ width, height }) =>
  Boolean(width && height) && (Math.min(width, height) < 1200 || Math.max(width, height) < 1800);

export const printSize = ({ width, height }) =>
  [width, height].map((pixels) => ((pixels / PRINT_DPI) * 2.54).toFixed(0)).join(" × ") + " cm";

export async function loadImage(blob) {
  const url = URL.createObjectURL(blob);
  try {
    const image = new Image();
    image.src = url;
    await image.decode();
    return image;
  } finally { URL.revokeObjectURL(url); }
}

/** A canvas copy of an image, no larger than the given longest side. Browsers apply the camera's rotation here. */
export function scaledCanvas(image, maxSide = Infinity) {
  const width = image.naturalWidth || image.width;
  const height = image.naturalHeight || image.height;
  const scale = Math.min(1, maxSide / Math.max(width, height));
  const canvas = document.createElement("canvas");
  canvas.width = Math.max(1, Math.round(width * scale));
  canvas.height = Math.max(1, Math.round(height * scale));
  const context = canvas.getContext("2d");
  context.imageSmoothingQuality = "high";
  context.drawImage(image, 0, 0, canvas.width, canvas.height);
  return canvas;
}

export const canvasBlob = (canvas, type = "image/jpeg", quality = 0.95) => new Promise((resolve, reject) =>
  canvas.toBlob((blob) => blob ? resolve(blob) : reject(new Error("This photo is too large for your browser to save.")), type, quality));

export async function makePreview(image) {
  const canvas = scaledCanvas(image, PREVIEW_SIDE);
  const context = canvas.getContext("2d");
  context.globalCompositeOperation = "destination-over";
  context.fillStyle = "#ffffff";
  context.fillRect(0, 0, canvas.width, canvas.height);
  return canvasBlob(canvas, "image/jpeg", 0.82);
}
