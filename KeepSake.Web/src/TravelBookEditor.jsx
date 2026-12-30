import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { BaseFabricObject, Canvas, Circle, FabricImage, Rect, Textbox } from "fabric";
import PhotoImage from "./PhotoImage.jsx";
import { MARGIN_TEXT, PRINT_SPEC, TRIM_TEXT } from "./print-spec.js";
import { apiRequest as api, fileUrl, openOrderLink } from "./session.js";
import "./travel-book-editor.css";

// Fabric 7 measures positions from an object's centre by default. Every layout here uses the top-left corner.
BaseFabricObject.ownDefaults.originX = "left";
BaseFabricObject.ownDefaults.originY = "top";

const PAGE_WIDTH = 794;
const PAGE_HEIGHT = 1140;
const MIN_PAGES = 8;
const MAX_PAGES = 48;
const FONTS = ["Alegreya", "Fira Sans"];
const TEMPLATES = [
  ["classic", "Classic travel", "#F4EEF3", "#1F2A4D"], ["postcard", "Postcard", "#FFFFFF", "#1F2A4D"],
  ["panorama", "Panorama", "#F4EEF3", "#8A3F7A"], ["scrapbook", "Scrapbook", "#FFFFFF", "#8A3F7A"],
  ["minimal", "Quiet minimal", "#FFFFFF", "#121A33"], ["editorial", "Editorial", "#F4EEF3", "#121A33"],
  ["grid", "Photo grid", "#F4EEF3", "#1F2A4D"], ["filmstrip", "Film strip", "#1F2A4D", "#FFFFFF"],
  ["journal", "Field journal", "#F4EEF3", "#5B6378"], ["map", "Atlas", "#FFFFFF", "#5B6378"],
  ["polaroid", "Polaroid", "#F4EEF3", "#121A33"], ["fullbleed", "Full bleed", "#1F2A4D", "#C894BC"],
  ["collage", "Collected", "#F4EEF3", "#8A3F7A"], ["typography", "Big story", "#FFFFFF", "#1F2A4D"],
  ["ticket", "Ticket stubs", "#F4EEF3", "#5B6378"], ["gallery", "Gallery wall", "#FFFFFF", "#121A33"],
  ["botanical", "Botanical", "#F4EEF3", "#1F2A4D"], ["modern", "Modern blocks", "#FFFFFF", "#8A3F7A"],
  ["heritage", "Heritage", "#F4EEF3", "#121A33"], ["adventure", "Adventure log", "#1F2A4D", "#C894BC"],
];
const DEFAULT_LAYOUT = JSON.stringify({ version: "7.4.0", objects: [], background: "#ffffff" });

function colorFor(templateName) {
  return TEMPLATES.find(([id]) => id === templateName)?.slice(2) || TEMPLATES[0].slice(2);
}

function objectName(object, index) {
  if (object.name) return object.name;
  if (object.type === "textbox" || object.type === "i-text" || object.type === "text") return (object.text || "Text").slice(0, 22);
  if (object.type === "image") return `Photo ${index + 1}`;
  if (object.type === "rect") return `Frame ${index + 1}`;
  return `Layer ${index + 1}`;
}

export default function TravelBookEditor() {
  const query = useMemo(() => new URLSearchParams(window.location.search), []);
  const trackingToken = query.get("token") || "";
  const bookId = decodeURIComponent(window.location.pathname.slice("/travel-books/".length));
  const tokenParam = trackingToken ? `?trackingToken=${encodeURIComponent(trackingToken)}` : "";
  const canvasElement = useRef(null);
  const fabricCanvas = useRef(null);
  const saveTimer = useRef(null);
  const pagesRef = useRef([]);
  const saveQueue = useRef(Promise.resolve());
  const [book, setBook] = useState(null);
  const bookRef = useRef(null);
  bookRef.current = book;
  const [bookLoaded, setBookLoaded] = useState(false);
  const [pages, setPages] = useState([]);
  const [pageNumber, setPageNumber] = useState(1);
  const [selected, setSelected] = useState(null);
  const [layers, setLayers] = useState([]);
  const [photos, setPhotos] = useState([]);
  const [title, setTitle] = useState("My Travel Book");
  const [templateName, setTemplateName] = useState("classic");
  const [pageCount, setPageCount] = useState(24);
  const [status, setStatus] = useState("Loading your book…");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  const syncLayers = useCallback(() => {
    const canvas = fabricCanvas.current;
    if (!canvas) return;
    const objects = canvas.getObjects();
    setLayers(objects.map((object, index) => ({ object, index, name: objectName(object, index) })));
    setSelected(canvas.getActiveObject() || null);
  }, []);

  const persistPage = useCallback(async (number = pageNumber, canvas = fabricCanvas.current) => {
    if (!canvas || !bookId || bookRef.current?.status === 1) return undefined;
    const layoutJson = JSON.stringify(canvas.toObject(["name"]));
    const saveRequest = async () => {
      try {
        await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/pages/${number}${tokenParam}`, {
          method: "PUT",
          body: JSON.stringify({ pageNumber: number, layoutJson }),
        });
        setPages((current) => {
          const next = [...current.filter((page) => page.pageNumber !== number), { pageNumber: number, layoutJson }];
          pagesRef.current = next;
          return next;
        });
        setStatus(`Page ${number} saved · ${new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`);
        setError("");
        return layoutJson;
      } catch (requestError) {
        setError(requestError.message);
        setStatus("Save failed");
        throw requestError;
      }
    };
    const queuedSave = saveQueue.current.catch(() => undefined).then(saveRequest);
    saveQueue.current = queuedSave.catch(() => undefined);
    return queuedSave;
  }, [bookId, pageNumber, tokenParam]);

  useEffect(() => {
    let active = true;
    // Lets the photo previews load for someone who came through the private order link.
    openOrderLink(trackingToken);
    Promise.all([
      api(`/api/v1/travel-books/${encodeURIComponent(bookId)}${tokenParam}`),
      api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/library${tokenParam}`),
    ]).then(([result, eventPhotos]) => {
      if (!active) return;
      setBook(result);
      setBookLoaded(true);
      setPages(result.pages || []);
      pagesRef.current = result.pages || [];
      setTitle(result.title);
      setTemplateName(result.templateName);
      setPageCount(result.pageCount);
      setPhotos(eventPhotos);
      setStatus(result.status === 1 ? "Sent for print" : "All changes save automatically");
    }).catch((requestError) => { if (active) { setError(requestError.message); setStatus("Could not open book"); } });
    return () => { active = false; };
  }, [bookId, tokenParam]);

  useEffect(() => {
    if (!bookLoaded || !canvasElement.current) return undefined;
    let alive = true;
    const canvas = new Canvas(canvasElement.current, {
      width: PAGE_WIDTH,
      height: PAGE_HEIGHT,
      backgroundColor: "#ffffff",
      preserveObjectStacking: true,
      selection: true,
    });
    fabricCanvas.current = canvas;
    const refresh = () => syncLayers();
    canvas.on("selection:created", refresh);
    canvas.on("selection:updated", refresh);
    canvas.on("selection:cleared", refresh);
    canvas.on("object:added", refresh);
    canvas.on("object:removed", refresh);
    canvas.on("object:modified", () => {
      refresh();
      window.clearTimeout(saveTimer.current);
      saveTimer.current = window.setTimeout(() => persistPage(pageNumber, canvas), 900);
    });
    const saved = pages.find((page) => page.pageNumber === pageNumber);
    canvas.loadFromJSON(saved?.layoutJson || DEFAULT_LAYOUT).then(() => {
      if (!alive) return;
      canvas.setDimensions({ width: PAGE_WIDTH, height: PAGE_HEIGHT });
      canvas.renderAll();
      refresh();
    }).catch((loadError) => setError(`Could not load page ${pageNumber}: ${loadError.message}`));
    return () => {
      alive = false;
      window.clearTimeout(saveTimer.current);
      if (fabricCanvas.current === canvas) fabricCanvas.current = null;
      void canvas.dispose();
    };
  }, [bookLoaded, pageNumber, syncLayers, persistPage]);

  useEffect(() => () => window.clearTimeout(saveTimer.current), []);

  const saveMetadata = async (updates = {}) => {
    if (!book || book.status === 1) return;
    const data = { title, templateName, pageCount, ...updates };
    const result = await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}${tokenParam}`, {
      method: "PUT",
      body: JSON.stringify(data),
    });
    setBook((current) => ({ ...current, ...result }));
    setTitle(data.title);
    setTemplateName(data.templateName);
    setPageCount(data.pageCount);
  };

  const switchPage = async (nextPage) => {
    if (nextPage < 1 || nextPage > pageCount || nextPage === pageNumber) return;
    window.clearTimeout(saveTimer.current);
    await persistPage(pageNumber);
    setPageNumber(nextPage);
  };

  const changePageCount = async (nextCount) => {
    window.clearTimeout(saveTimer.current);
    try {
      if (pageNumber <= pageCount) await persistPage(pageNumber);
      await saveMetadata({ pageCount: nextCount });
      if (pageNumber > nextCount) setPageNumber(nextCount);
    } catch (requestError) { setError(requestError.message); }
  };

  const editCanvas = (action) => {
    const canvas = fabricCanvas.current;
    if (!canvas || book?.status === 1) return;
    action(canvas);
    canvas.renderAll();
    syncLayers();
    window.clearTimeout(saveTimer.current);
    saveTimer.current = window.setTimeout(() => persistPage(pageNumber, canvas), 900);
  };

  const addText = (text = "Your story here") => editCanvas((canvas) => {
    const box = new Textbox(text, {
      left: 100, top: 150, width: 580, fontFamily: "Alegreya",
      fontSize: text === "Your story here" ? 54 : 30, fill: "#26352d",
      textAlign: "center", editable: true, name: text,
    });
    canvas.add(box);
    canvas.setActiveObject(box);
    box.enterEditing();
    box.selectAll();
  });

  const addPhoto = async (url, name = "Travel photo") => {
    try {
      const image = await FabricImage.fromURL(url, { crossOrigin: "anonymous" });
      const maxWidth = 680;
      const maxHeight = 760;
      const scale = Math.min(maxWidth / image.width, maxHeight / image.height, 1);
      image.set({
        left: (PAGE_WIDTH - image.width * scale) / 2,
        top: 190,
        scaleX: scale,
        scaleY: scale,
        name,
        cornerStyle: "circle",
        transparentCorners: false,
      });
      editCanvas((canvas) => {
        canvas.add(image);
        canvas.setActiveObject(image);
      });
    } catch (requestError) { setError(`Could not add that photo: ${requestError.message}`); }
  };

  /** Copies a photo from the order's library into the book, then puts it on the page. */
  const addLibraryPhoto = async (photo) => {
    setBusy(true);
    setError("");
    try {
      const used = await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/library/${photo.id}${tokenParam}`, { method: "POST" });
      await addPhoto(fileUrl(used.fileUrl), used.fileName);
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };

  const uploadPhoto = async (file) => {
    if (!file) return;
    setBusy(true);
    setError("");
    try {
      const formData = new FormData();
      formData.append("uploadFile", file);
      formData.append("trackingToken", trackingToken);
      const uploaded = await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/photos`, { method: "POST", body: formData });
      await addPhoto(fileUrl(uploaded.fileUrl), uploaded.fileName);
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };

  const applyTemplate = (name) => {
    const canvas = fabricCanvas.current;
    if (!canvas || book?.status === 1) return;
    if (canvas.getObjects().length > 0 && !window.confirm("Apply this template and replace the current page contents?")) return;
    const [background, foreground] = colorFor(name);
    canvas.clear();
    canvas.backgroundColor = background;
    const selectedTemplate = TEMPLATES.find(([id]) => id === name);
    const titleText = selectedTemplate?.[1] || "A page from the journey";
    if (name === "fullbleed" || name === "filmstrip") {
      canvas.add(new Rect({ left: 26, top: 26, width: PAGE_WIDTH - 52, height: PAGE_HEIGHT - 52, fill: "transparent", stroke: foreground, strokeWidth: 3, name: "Page border" }));
      canvas.add(new Textbox(titleText.toUpperCase(), { left: 80, top: 930, width: PAGE_WIDTH - 160, fontSize: 24, fontFamily: "Fira Sans", fill: foreground, textAlign: "center", charSpacing: 180, name: "Template title" }));
    } else if (name === "grid" || name === "collage" || name === "gallery") {
      for (let index = 0; index < 4; index += 1) {
        canvas.add(new Rect({ left: index % 2 ? 410 : 70, top: index > 1 ? 570 : 150, width: 310, height: 360, fill: index % 2 ? "#e5e0d7" : "#deded6", stroke: foreground, strokeWidth: 2, name: `Photo placeholder ${index + 1}` }));
      }
      canvas.add(new Textbox(titleText, { left: 80, top: 1010, width: PAGE_WIDTH - 160, fontSize: 30, fontFamily: "Alegreya", fill: foreground, textAlign: "center", name: "Template title" }));
    } else {
      canvas.add(new Rect({ left: 52, top: 52, width: PAGE_WIDTH - 104, height: PAGE_HEIGHT - 104, fill: "transparent", stroke: foreground, strokeWidth: name === "minimal" ? 1 : 2, name: "Page frame" }));
      canvas.add(new Circle({ left: PAGE_WIDTH / 2 - 9, top: 78, radius: 9, fill: foreground, name: "Template ornament" }));
      canvas.add(new Textbox(titleText, { left: 90, top: 110, width: PAGE_WIDTH - 180, fontSize: name === "typography" ? 68 : 40, fontFamily: name === "adventure" ? "Fira Sans" : "Alegreya", fill: foreground, textAlign: "center", name: "Template title" }));
      canvas.add(new Rect({ left: 110, top: 270, width: PAGE_WIDTH - 220, height: 560, fill: "rgba(255,255,255,0.12)", stroke: `${foreground}88`, strokeWidth: 2, name: "Photo frame — add a photo here" }));
      canvas.add(new Textbox("Add a photo from your trip", { left: 130, top: 525, width: PAGE_WIDTH - 260, fontSize: 24, fontFamily: "Fira Sans", fill: foreground, textAlign: "center", name: "Photo prompt" }));
      canvas.add(new Textbox(`PAGE ${String(pageNumber).padStart(2, "0")}`, { left: 120, top: 960, width: PAGE_WIDTH - 240, fontSize: 16, fontFamily: "Fira Sans", fill: foreground, textAlign: "center", charSpacing: 170, name: "Page number" }));
    }
    canvas.renderAll();
    syncLayers();
    setTemplateName(name);
    saveMetadata({ templateName: name }).catch((requestError) => setError(requestError.message));
    persistPage(pageNumber, canvas).catch(() => {});
  };

  const saveAll = async () => {
    setBusy(true);
    setError("");
    try {
      if (book?.status === 1) {
        setStatus("Sent for print");
        return;
      }
      const canvas = fabricCanvas.current;
      for (let number = 1; number <= pageCount; number += 1) {
        if (number === pageNumber && canvas) {
          await persistPage(number, canvas);
        } else {
          const existing = pagesRef.current.find((page) => page.pageNumber === number);
          await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/pages/${number}${tokenParam}`, {
            method: "PUT",
            body: JSON.stringify({ pageNumber: number, layoutJson: existing?.layoutJson || DEFAULT_LAYOUT }),
          });
        }
      }
      setStatus("Every page saved");
    } catch (requestError) { setError(requestError.message); throw requestError; }
    finally { setBusy(false); }
  };

  const downloadPdf = async () => {
    setBusy(true);
    setError("");
    try {
      await saveAll();
      const { downloadTravelBookPdf } = await import("./travel-book-export.js");
      await downloadTravelBookPdf({ title, pageCount, pages: pagesRef.current });
      setStatus("Digital PDF downloaded");
    } catch (requestError) { setError(`PDF export failed: ${requestError.message}`); }
    finally { setBusy(false); }
  };

  const submitForPrint = async () => {
    if (!window.confirm("Send this Travel Book for print? You cannot change it after that.")) return;
    setBusy(true);
    setError("");
    try {
      await saveAll();
      await api(`/api/v1/travel-books/${encodeURIComponent(bookId)}/submit-for-print${tokenParam}`, { method: "POST" });
      setBook((current) => ({ ...current, status: 1 }));
      setStatus("Sent for print");
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };

  const selectedIndex = selected ? fabricCanvas.current?.getObjects().indexOf(selected) ?? -1 : -1;
  const textSelected = selected && ["textbox", "i-text", "text"].includes(selected.type);
  const orderId = new URLSearchParams(window.location.search).get("order");
  const orderHref = trackingToken ? `/track?token=${encodeURIComponent(trackingToken)}` : orderId ? `/order/${orderId}` : "/account";
  const lock = !book || book.status === 1;

  return <main className="travel-editor">
    <header className="travel-editor-topbar"><a href={orderHref} className="travel-editor-back">← Back to your order</a><div className="travel-editor-brand"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /> <b>TRAVEL BOOK STUDIO</b></div><div className="travel-save-status"><i className={status.toLowerCase().includes("fail") ? "is-error" : ""} />{status}</div></header>
    <div className="travel-editor-heading"><div><p>YOUR JOURNEY, PAGE BY PAGE</p><input aria-label="Travel Book title" value={title} disabled={lock} onChange={(e) => setTitle(e.target.value)} onBlur={() => saveMetadata().catch((requestError) => setError(requestError.message))} /><small>Trim {TRIM_TEXT} · portrait · {pageCount} pages</small></div>    <div className="travel-editor-actions"><label>Pages<select value={pageCount} disabled={lock || Boolean(book?.purchasedPageCount)} onChange={(e) => changePageCount(Number(e.target.value))}>{Array.from({ length: (MAX_PAGES - MIN_PAGES) / 4 + 1 }, (_, index) => MIN_PAGES + index * 4).map((count) => <option key={count} value={count}>{count}</option>)}</select></label><button disabled={busy || !book} onClick={downloadPdf}>Download digital PDF ↓</button><button className="travel-submit-button" disabled={busy || lock} onClick={submitForPrint}>{book?.status === 1 ? "Sent for print ✓" : "Send book for print →"}</button></div></div>
    {error && <div className="travel-editor-error" role="alert">{error}</div>}
    {book?.status === 1 && <div className="travel-editor-locked">Your book is with us for printing. We email you the balance to pay, with the delivery cost, before we print it. You can still download the digital PDF. <a href={orderHref}>Back to your order</a></div>}
    <div className="travel-print-spec-banner"><strong>Print setup</strong><span>A4 portrait · {TRIM_TEXT} trim · {MARGIN_TEXT}</span><small>Keep text inside the safe area. To fill a page to its edge, let the photo reach or pass the edge. The digital PDF is for screens. We make the print file, in the printer’s colours, when you send the book for print.</small></div>
    <div className="travel-workspace">
      <aside className="travel-tool-panel">
        <section><h2>PAGE TEMPLATE</h2><div className="travel-template-grid">{TEMPLATES.map(([id, name, background, foreground]) => <button key={id} disabled={lock} className={templateName === id ? "active" : ""} title={name} onClick={() => applyTemplate(id)}><span style={{ backgroundColor: background, color: foreground }}><i /><b>{name.slice(0, 1)}</b></span><small>{name}</small></button>)}</div></section>
        <section><h2>ADD TO PAGE</h2><div className="travel-tool-buttons"><button disabled={lock} onClick={() => addText()}>＋ Heading</button><button disabled={lock} onClick={() => addText("Add a caption…")}>＋ Caption</button><label className="travel-file-button">↑ Upload photo<input type="file" accept="image/jpeg,image/png,image/webp" disabled={lock || busy} onChange={(e) => uploadPhoto(e.target.files?.[0])} /></label></div>
          {!!photos.length && <><h3>YOUR PHOTOS</h3><div className="travel-photo-library">{photos.map((photo) => <button key={photo.id} disabled={lock || busy} title={photo.fileName} aria-label={`Add ${photo.fileName}`} onClick={() => addLibraryPhoto(photo)}><PhotoImage photo={photo} version={photo.editedAt ? "edited-preview" : "preview"} alt="" /></button>)}</div></>}
        </section>
        <section><div className="travel-layers-head"><h2>LAYERS</h2><div><button title="Move selected layer up" disabled={lock || selectedIndex < 0} onClick={() => editCanvas((canvas) => canvas.bringObjectForward(selected))}>↑</button><button title="Move selected layer down" disabled={lock || selectedIndex <= 0} onClick={() => editCanvas((canvas) => canvas.sendObjectBackwards(selected))}>↓</button><button title="Delete selected layer" disabled={lock || !selected} onClick={() => editCanvas((canvas) => canvas.remove(selected))}>×</button></div></div>
          <div className="travel-layer-list">{layers.slice().reverse().map(({ object, index, name }) => <button className={selected === object ? "active" : ""} key={`${index}-${name}`} onClick={() => editCanvas((canvas) => canvas.setActiveObject(object))}><span>◫</span>{name}</button>)}{!layers.length && <small>Add a template, photo or text to start layering your page.</small>}</div>
        </section>
      </aside>
      <section className="travel-canvas-area"><div className="travel-canvas-toolbar"><span>PAGE {String(pageNumber).padStart(2, "0")} <i>/ {String(pageCount).padStart(2, "0")}</i></span>{textSelected && <div className="travel-text-tools"><select value={selected.fontFamily || "Alegreya"} aria-label="Font family" onChange={(e) => editCanvas(() => selected.set("fontFamily", e.target.value))}>{FONTS.map((font) => <option key={font} value={font}>{font}</option>)}</select><input aria-label="Font size" type="number" min="8" max="160" value={Math.round(selected.fontSize || 32)} onChange={(e) => editCanvas(() => selected.set("fontSize", Number(e.target.value)))} /><input aria-label="Text colour" type="color" value={typeof selected.fill === "string" && selected.fill.startsWith("#") ? selected.fill : "#121A33"} onChange={(e) => editCanvas(() => selected.set("fill", e.target.value))} /><button title="Toggle bold" onClick={() => editCanvas(() => selected.set("fontWeight", selected.fontWeight === "bold" ? "normal" : "bold"))}><b>B</b></button><button title="Toggle italic" onClick={() => editCanvas(() => selected.set("fontStyle", selected.fontStyle === "italic" ? "normal" : "italic"))}><i>I</i></button><select aria-label="Text alignment" value={selected.textAlign || "left"} onChange={(e) => editCanvas(() => selected.set("textAlign", e.target.value))}><option value="left">Left</option><option value="center">Center</option><option value="right">Right</option></select></div>}</div>
        <div className="travel-canvas-scroll"><div className="travel-canvas-paper"><canvas ref={canvasElement} /><div className="travel-print-safe-guide" aria-hidden="true"><span>{PRINT_SPEC.safeMarginMm} mm safe area</span></div></div></div>
        <div className="travel-page-nav"><button disabled={pageNumber <= 1} onClick={() => switchPage(pageNumber - 1)}>← Previous page</button><span>Drag objects to arrange · use corner handles to resize</span><button disabled={pageNumber >= pageCount} onClick={() => switchPage(pageNumber + 1)}>Next page →</button></div>
      </section>
      <aside className="travel-pages-panel"><div className="travel-pages-heading"><p>YOUR BOOK</p><strong>{pageCount} pages</strong></div><div className="travel-page-list">{Array.from({ length: pageCount }, (_, index) => index + 1).map((number) => {
        const saved = pages.find((page) => page.pageNumber === number);
        return <button key={number} className={number === pageNumber ? "active" : ""} onClick={() => switchPage(number)}><span>{String(number).padStart(2, "0")}</span><div className="travel-page-thumb">{saved ? <i>✓</i> : <small>Blank page</small>}</div></button>;
      })}</div><p className="travel-print-note">Photos print best at {PRINT_SPEC.minPhotoDpi} dpi or more, so use your original photos and not copies from a chat app.</p></aside>
    </div>
    <footer className="travel-editor-footer"><span>Autosave is on · Your design stays private to your order</span><button disabled={busy || !book} onClick={() => saveAll().catch(() => {})}>{busy ? "Saving…" : "Save all pages"}</button></footer>
  </main>;
}
