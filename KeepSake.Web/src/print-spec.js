/** The client's print specifications. Change them here: the print PDF and the texts about it follow. */
export const PRINT_SPEC = {
  trimWidthIn: 8.25,
  trimHeightIn: 11.85,
  bleedMm: 1,
  safeMarginMm: 1,
  /** Text is drawn at this resolution. Frames and shapes are vectors, which have no resolution. */
  textDpi: 1200,
  /** Photos keep their own pixels. Only a photo with more detail than this is made smaller. */
  maxPhotoDpi: 1200,
  /** Admins are told about photos that print with less detail than this. */
  minPhotoDpi: 300,
  /** 1 to 100. */
  photoQuality: 94,
  profile: {
    file: "/print/FOGRA39L_coated.icc",
    /** The name of the printing condition in the ICC registry, written into the PDF for the printer. */
    condition: "FOGRA39",
    description: "Offset on coated paper, ISO 12647-2 (FOGRA39)",
  },
};

export const TRIM_TEXT = `${PRINT_SPEC.trimWidthIn} × ${PRINT_SPEC.trimHeightIn} in`;
export const MARGIN_TEXT = PRINT_SPEC.bleedMm === PRINT_SPEC.safeMarginMm
  ? `${PRINT_SPEC.bleedMm} mm bleed and safe margin`
  : `${PRINT_SPEC.bleedMm} mm bleed, ${PRINT_SPEC.safeMarginMm} mm safe margin`;
