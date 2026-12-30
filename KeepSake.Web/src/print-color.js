import { instantiate } from "./vendor/lcms/lcms.min.js";
import wasmUrl from "./vendor/lcms/lcms.wasm?url";

// Little CMS pixel formats and options, from lcms2.h.
const RGBA_8 = (4 << 16) | (1 << 7) | (3 << 3) | 1;
const CMYK_8 = (6 << 16) | (4 << 3) | 1;
const RELATIVE_COLORIMETRIC = 1;
const BLACK_POINT_COMPENSATION = 0x2000;

/** Loads the printer's colour profile and returns the conversions from screen colours to its inks. */
export async function openCmykConverter(profileUrl) {
  const [lcms, response] = await Promise.all([instantiate({ locateFile: () => wasmUrl }), fetch(profileUrl)]);
  const bytes = new Uint8Array(await response.arrayBuffer());
  // The dev server answers a missing file with a web page, so look at the content too.
  if (!response.ok || String.fromCharCode(...bytes.subarray(36, 40)) !== "acsp") throw new Error(`The colour profile ${profileUrl} is missing.`);
  if (String.fromCharCode(...bytes.subarray(16, 20)) !== "CMYK") throw new Error(`The colour profile ${profileUrl} is not a CMYK profile.`);
  const source = lcms.cmsCreate_sRGBProfile();
  const target = lcms.cmsOpenProfileFromMem(bytes, bytes.length);
  const transform = target && lcms.cmsCreateTransform(source, RGBA_8, target, CMYK_8, RELATIVE_COLORIMETRIC, BLACK_POINT_COMPENSATION);
  if (!transform) throw new Error(`The colour profile ${profileUrl} cannot be used.`);

  /** RGBA pixels in, CMYK pixels out, one byte per ink. */
  const pixels = (rgba) => lcms.cmsDoTransform(transform, rgba, rgba.length / 4).subarray(0, rgba.length);
  return {
    profile: bytes,
    pixels,
    /** One flat colour as four ink amounts from 0 to 1. Black stays pure black ink, so small text prints sharp. */
    color: ([red, green, blue]) => {
      if (!red && !green && !blue) return [0, 0, 0, 1];
      if (red === 255 && green === 255 && blue === 255) return [0, 0, 0, 0];
      return [...pixels(new Uint8Array([red, green, blue, 255]))].map((ink) => ink / 255);
    },
    close: () => {
      lcms.cmsDeleteTransform(transform);
      lcms.cmsCloseProfile(target);
      lcms.cmsCloseProfile(source);
    },
  };
}
