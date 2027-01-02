import assert from "node:assert/strict";
import test from "node:test";
import { pairUnits } from "./word-document.js";

const photo = (image, text = "", row = false) => ({ images: [image], text, row });
const text = (value, row = false) => ({ images: [], text: value, row });
const notes = (units) => pairUnits(units).photos.map(({ image, note }) => [image, note]);

test("text under a photo belongs to it, and the opening text is general", () => {
  const units = [text("Keep it warm"), photo("a"), text("Brighten"), text("Crop"), photo("b"), text("Black and white")];
  assert.deepEqual(notes(units), [["a", "Brighten\nCrop"], ["b", "Black and white"]]);
  assert.equal(pairUnits(units).general, "Keep it warm");
});

test("text comes first when the document starts with text and ends with a photo", () => {
  assert.deepEqual(notes([text("One"), photo("a"), text("Two"), photo("b")]), [["a", "One"], ["b", "Two"]]);
});

test("photos with nothing between them share the text", () => {
  assert.deepEqual(notes([photo("a"), photo("b"), text("Brighten both")]), [["a", "Brighten both"], ["b", "Brighten both"]]);
});

test("table rows keep their own text, and text after the table is general", () => {
  const units = [text("Photo\nRequest", true), photo("a", "Crop", true), photo("b", "Fix colours", true), text("Thank you")];
  assert.deepEqual(notes(units), [["a", "Crop"], ["b", "Fix colours"]]);
  assert.equal(pairUnits(units).general, "Photo\nRequest\nThank you");
});

test("a document without photos is all general text", () => {
  assert.deepEqual(pairUnits([text("Only words")]), { general: "Only words", photos: [] });
  assert.deepEqual(pairUnits([]), { general: "", photos: [] });
});
