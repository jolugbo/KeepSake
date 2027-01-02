import { useCallback, useEffect, useRef, useState } from "react";
import PhotoImage from "./PhotoImage.jsx";
import { PhotoState } from "./PhotoLibrary.jsx";
import { ADJUSTMENTS, CROPS, LOOKS, PhotoEditor } from "./photo-editor.js";
import WordDocuments from "./WordDocuments.jsx";
import { downloadPhoto, isSmall, loadImage, photoBlob, printSize } from "./photo-files.js";
import { apiRequest, clearSession, getSession, goToLogin, homeFor, isAdmin, isDesigner, openOrderLink } from "./session.js";
import "./photo-studio.css";

const MAX_PNG_BYTES = 90 * 1024 * 1024;
const FONTS = ["Alegreya", "Fira Sans"];

/**
 * /photo-studio/{order} for the designer, admins and the order's customer, who can also use the order's private link (?token=…);
 * /photo-studio/event/{event} for the event's owner.
 */
async function loadJob() {
  const [, , first = "", second = ""] = window.location.pathname.split("/");
  if (first !== "event") return apiRequest(`/api/v1/photos/orders/${encodeURIComponent(first)}`);
  const [item, photos] = await Promise.all(["events", "photos/events"].map((path) => apiRequest(`/api/v1/${path}/${encodeURIComponent(second)}`)));
  return { eventName: item.name, photos: photos.photos.filter((photo) => photo.status === 1), documents: photos.documents };
}

export default function PhotoStudio() {
  const [session] = useState(getSession);
  const [token] = useState(() => new URLSearchParams(window.location.search).get("token") || "");
  const staff = isAdmin(session) || isDesigner(session);
  const [job, setJob] = useState(null);
  const [photoId, setPhotoId] = useState(() => new URLSearchParams(window.location.search).get("photo") || "");
  const [error, setError] = useState("");
  const dirty = useRef(false);

  useEffect(() => {
    if (!session && !token) { goToLogin(); return; }
    openOrderLink(token);
    loadJob().then((result) => {
      setJob(result);
      setPhotoId((current) => result.photos.some((photo) => photo.id === current) ? current
        : (result.photos.find((photo) => photo.needsEditing) || result.photos[0])?.id || "");
    }).catch((requestError) => {
      if (requestError.status === 401 && !token) { clearSession(); goToLogin(); return; }
      setError(requestError.status === 404 ? staff ? "This order is not assigned to you, or it no longer exists." : "We could not find these photos in your account." : requestError.message);
    });
  }, []);
  useEffect(() => {
    const warn = (event) => { if (dirty.current) event.preventDefault(); };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, []);
  if (!session && !token) return null;
  const [, , first] = window.location.pathname.split("/");
  const back = staff ? homeFor(session) : token ? `/track?token=${encodeURIComponent(token)}` : first === "event" ? "/account" : `/order/${first}`;

  const choose = (id) => {
    if (id === photoId || (dirty.current && !window.confirm("Leave this photo without saving your changes?"))) return;
    dirty.current = false;
    setPhotoId(id);
  };
  const photo = job?.photos.find((item) => item.id === photoId);
  const waiting = job?.photos.filter((item) => item.needsEditing).length;
  return <main className="studio">
    <aside className="studio-rail">
      <a href={back}>← {staff || first === "event" ? "Back" : "Back to your order"}</a>
      {job && <><h1>{job.eventName || job.customerName}</h1><p>{job.orderNumber ? `Order ${job.orderNumber}. ` : ""}{waiting ? `${waiting} of ${job.photos.length} photos to edit.` : "No photos are waiting for editing."}</p>
        <ul>{job.photos.map((item) => <li key={item.id}><button type="button" aria-current={item.id === photoId} aria-label={`Edit ${item.fileName}`} onClick={() => choose(item.id)}>
          <PhotoImage photo={item} version={item.editedAt ? "edited-preview" : "preview"} alt="" /><PhotoState photo={item} /></button></li>)}</ul>
        <WordDocuments documents={job.documents} /></>}
    </aside>
    {error ? <p className="studio-message" role="alert">{error}</p>
      : !job ? <p className="studio-message">Opening the photo studio…</p>
        : !photo ? <p className="studio-message">{staff ? "The customer has not uploaded any photos for this order yet." : "There are no photos to edit here yet. Go back to your account to upload some."}</p>
          : <Workbench key={photo.id} photo={photo} staff={staff} back={back} onDirty={(value) => { dirty.current = value; }}
            onSaved={(next) => setJob((current) => ({ ...current, photos: current.photos.map((item) => item.id === next.id ? next : item) }))} />}
  </main>;
}

function Workbench({ photo, staff, back, onDirty, onSaved }) {
  const stage = useRef(null);
  const holder = useRef(null);
  const editor = useRef(null);
  const original = useRef(null);
  const basedOn = useRef("");
  const [state, setState] = useState(null);
  const [message, setMessage] = useState("Loading photo…");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const [comparing, setComparing] = useState("");
  const [ratio, setRatio] = useState("free");

  const fit = useCallback(() => {
    if (stage.current) editor.current?.fit(stage.current.clientWidth - 48, stage.current.clientHeight - 48);
  }, []);

  useEffect(() => {
    const element = document.createElement("canvas");
    holder.current.append(element);
    const current = new PhotoEditor(element, (next) => { setState(next); onDirty(next.dirty); });
    editor.current = current;
    Promise.all([photoBlob(photo, "original"), apiRequest(`/api/v1/photos/${photo.id}/edit`)]).then(async ([blob, saved]) => {
      const image = await loadImage(blob);
      if (current.disposed) return;
      basedOn.current = saved.editedAt || "";
      original.current = { url: URL.createObjectURL(blob), type: blob.type };
      await current.open(image, saved.layoutJson);
      fit();
      setMessage("");
    }).catch((requestError) => { if (!current.disposed) { setMessage(""); setError(`Could not open this photo: ${requestError.message}`); } });
    const keys = (event) => {
      if (event.target.closest?.("input,textarea,select") || current.canvas.getActiveObject()?.isEditing) return;
      const key = event.key.toLowerCase();
      if ((event.ctrlKey || event.metaKey) && (key === "z" || key === "y")) { event.preventDefault(); current.step(key === "y" || event.shiftKey ? 1 : -1); }
      else if (key === "delete" || key === "backspace") current.arrange("delete");
    };
    window.addEventListener("keydown", keys);
    window.addEventListener("resize", fit);
    return () => {
      window.removeEventListener("keydown", keys);
      window.removeEventListener("resize", fit);
      if (original.current) URL.revokeObjectURL(original.current.url);
      const { parentElement } = current.canvas.elements.container || {};
      void current.dispose();
      parentElement?.replaceChildren();
    };
  }, []);

  const run = (action) => editor.current?.doc && action(editor.current);
  const save = () => run(async (current) => {
    setSaving(true);
    setError("");
    try {
      let result = await current.export(original.current.type === "image/png" ? "image/png" : "image/jpeg");
      if (result.file.size > MAX_PNG_BYTES) result = await current.export("image/jpeg");
      const form = new FormData();
      form.append("uploadFile", result.file, "edited");
      form.append("preview", result.preview, "preview.jpg");
      form.append("layoutJson", result.layoutJson);
      form.append("basedOn", basedOn.current);
      const next = await apiRequest(`/api/v1/photos/${photo.id}/edit`, { method: "PUT", body: form });
      basedOn.current = next.editedAt;
      current.markSaved(result.layoutJson);
      onSaved(next);
      setMessage(staff ? "Saved. The customer can see your edited version." : next.editsLocked ? "Saved. Once the deposit is paid, your designer uses this version." : "Saved. Your designer will use this version.");
    } catch (requestError) { setError(`Not saved: ${requestError.message}`); }
    finally { setSaving(false); }
  });
  const download = async () => {
    try { await downloadPhoto(photo, "edited"); } catch (requestError) { setError(requestError.message); }
  };
  const crop = (key) => run((current) => {
    setRatio(key);
    const { naturalWidth, naturalHeight } = current.image;
    current.startCrop(key === "original" ? naturalWidth / naturalHeight : CROPS.find(([id]) => id === key)[2]);
  });
  const ready = Boolean(state);
  const compare = { onPointerDown: () => setComparing(original.current.url), onPointerUp: () => setComparing(""), onPointerLeave: () => setComparing(""),
    onKeyDown: (event) => { if (event.key === " " || event.key === "Enter") setComparing(original.current.url); }, onKeyUp: () => setComparing(""), onBlur: () => setComparing("") };
  const { selected } = state || {};

  return <>
    <section className="studio-main">
      <header className="studio-bar">
        <div><strong>{photo.fileName}</strong><small>{ready ? `${state.size.join(" × ")} pixels, prints sharply up to ${printSize({ width: state.size[0], height: state.size[1] })}` : ""}</small></div>
        <div className="studio-actions">
          <button type="button" disabled={!state?.canUndo || state.cropping} onClick={() => run((current) => current.step(-1))}>Undo</button>
          <button type="button" disabled={!state?.canRedo || state.cropping} onClick={() => run((current) => current.step(1))}>Redo</button>
          <button type="button" disabled={!ready} {...compare}>Hold to see original</button>
          <button type="button" disabled={!ready} aria-label="Zoom out" onClick={() => run((current) => current.setZoom(current.zoom / 1.25))}>−</button>
          <button type="button" disabled={!ready} onClick={fit}>Fit</button>
          <button type="button" disabled={!ready} aria-label="Zoom in" onClick={() => run((current) => current.setZoom(current.zoom * 1.25))}>+</button>
          {photo.editedAt && !photo.editsLocked && <button type="button" disabled={saving} onClick={download}>Download edited</button>}
          <button type="button" className="primary" disabled={!ready || saving || state.cropping || (!state.dirty && Boolean(photo.editedAt) && !photo.needsEditing)} onClick={save}>{saving ? "Saving full size…" : "Save"}</button>
        </div>
      </header>
      {photo.editsLocked && <p className="studio-note">You can edit and save now. Downloading the edited photo opens once the deposit is paid. <a href={back}>Go to payment</a></p>}
      {photo.editNote && <p className="studio-note"><strong>{staff ? "The customer asks:" : "Your instructions:"}</strong> {photo.editNote}</p>}
      {photo.editedAt && photo.editedByCustomer === staff && <p className="studio-note">{staff ? "The customer edited this photo. You are continuing from their version." : "Your designer edited this photo. You are continuing from their version."}</p>}
      {error && <p className="studio-note error" role="alert">{error}</p>}
      {message && <p className="studio-note" role="status">{message}</p>}
      <div className="studio-stage" ref={stage}><div className="studio-canvas" ref={holder} />{comparing && <div className="studio-original"><img src={comparing} alt="Original" /></div>}</div>
    </section>
    <aside className="studio-tools" aria-label="Editing tools"><fieldset disabled={!ready || saving}>
      {isSmall(photo) && <p className="studio-warning">This photo is small ({photo.width} × {photo.height}). {staff ? "Ask the customer for the original before using it large." : "If you have the original from the camera or phone, upload that instead."}</p>}
      <Panel title="Light and colour">
        <div className="studio-buttons"><button type="button" onClick={() => run((current) => current.autoEnhance())}>Auto enhance</button>
          <button type="button" onClick={() => run((current) => current.setAdjust(Object.fromEntries(ADJUSTMENTS.map(([key]) => [key, 0]))))}>Reset sliders</button></div>
        {ADJUSTMENTS.map(([key, label, min = -100]) => <Slider key={key} label={label} min={min} max={100} value={state?.adjust[key] ?? 0} onChange={(value) => run((current) => current.setAdjust({ [key]: value }))} />)}
        <label>Look<select value={state?.look ?? ""} onChange={(event) => run((current) => current.setLook(event.target.value))}>{LOOKS.map(([key, label]) => <option key={key} value={key}>{label}</option>)}</select></label>
      </Panel>
      <Panel title="Crop and turn">
        {state?.cropping ? <>
          <label>Shape<select value={ratio} onChange={(event) => crop(event.target.value)}>{CROPS.map(([key, label]) => <option key={key} value={key}>{label}</option>)}</select></label>
          <div className="studio-buttons"><button type="button" className="primary" onClick={() => run((current) => { current.finishCrop(true); fit(); })}>Apply crop</button><button type="button" onClick={() => run((current) => current.finishCrop(false))}>Cancel</button></div>
        </> : <>
          <div className="studio-buttons"><button type="button" onClick={() => crop("free")}>Crop</button><button type="button" onClick={() => run((current) => { current.rotate(-90); fit(); })}>Turn left</button><button type="button" onClick={() => run((current) => { current.rotate(90); fit(); })}>Turn right</button>
            <button type="button" onClick={() => run((current) => current.flip("x"))}>Mirror</button><button type="button" onClick={() => run((current) => current.flip("y"))}>Flip upside down</button></div>
          <Slider label="Straighten" min={-15} max={15} step={0.5} unit="°" value={state?.straighten ?? 0} onChange={(value) => run((current) => current.straighten(value))} />
        </>}
      </Panel>
      <Panel title="Remove blemishes">
        <div className="studio-buttons"><button type="button" aria-pressed={state?.tool === "repair"} disabled={state?.cropping} onClick={() => run((current) => current.setTool(current.tool === "repair" ? "select" : "repair"))}>{state?.tool === "repair" ? "Stop removing" : "Remove spots"}</button></div>
        <p>Click a spot, dust mark or small object. It is covered with the area next to it.</p>
        <Slider label="Spot size" min={4} max={120} value={state?.brush.repair ?? 24} onChange={(repair) => run((current) => current.setBrush({ repair }))} />
      </Panel>
      <Panel title="Text, shapes and drawing">
        <div className="studio-buttons">{[["Text", (current) => current.addText()], ["Box", (current) => current.addShape("box")], ["Circle", (current) => current.addShape("ellipse")], ["Line", (current) => current.addShape("line")]].map(([label, action]) =>
          <button key={label} type="button" disabled={state?.cropping} onClick={() => run(action)}>{label}</button>)}
          <button type="button" disabled={state?.cropping} aria-pressed={state?.tool === "draw"} onClick={() => run((current) => current.setTool(current.tool === "draw" ? "select" : "draw"))}>{state?.tool === "draw" ? "Stop drawing" : "Draw"}</button></div>
        <label className="studio-colour">Drawing colour<input type="color" value={state?.brush.color ?? "#8A3F7A"} onChange={(event) => run((current) => current.setBrush({ color: event.target.value }))} /></label>
        <Slider label="Brush width" min={1} max={80} value={state?.brush.width ?? 10} onChange={(width) => run((current) => current.setBrush({ width }))} />
        {selected && <div className="studio-selected"><h3>Selected {selected.kind === "textbox" ? "text" : selected.count > 1 ? "items" : "item"}</h3>
          {selected.kind === "textbox" && <>
            <label>Font<select value={selected.fontFamily} onChange={(event) => run((current) => current.changeSelected({ fontFamily: event.target.value }))}>{FONTS.map((font) => <option key={font}>{font}</option>)}</select></label>
            <Slider label="Text size" min={10} max={400} value={selected.fontSize} onChange={(fontSize) => run((current) => current.changeSelected({ fontSize }))} />
            <div className="studio-buttons"><button type="button" aria-pressed={selected.bold} onClick={() => run((current) => current.changeSelected({ fontWeight: selected.bold ? "normal" : "bold" }))}>Bold</button>
              {["left", "center", "right"].map((textAlign) => <button key={textAlign} type="button" aria-pressed={selected.textAlign === textAlign} onClick={() => run((current) => current.changeSelected({ textAlign }))}>{textAlign[0].toUpperCase() + textAlign.slice(1)}</button>)}</div></>}
          <label className="studio-colour">Colour<input type="color" value={/^#[0-9a-f]{6}$/i.test(selected.color) ? selected.color : "#ffffff"} onChange={(event) => run((current) => current.changeSelected({ color: event.target.value }))} /></label>
          <Slider label="Opacity" min={10} max={100} unit="%" value={Math.round(selected.opacity * 100)} onChange={(value) => run((current) => current.changeSelected({ opacity: value / 100 }))} />
          <div className="studio-buttons">{[["Bring to front", "front"], ["Send to back", "back"], ["Delete", "delete"]].map(([label, action]) => <button key={action} type="button" onClick={() => run((current) => current.arrange(action))}>{label}</button>)}</div></div>}
      </Panel>
      <button type="button" className="studio-restart" disabled={state?.cropping} onClick={() => run((current) => current.reset().then(fit))}>Start again from the original</button>
    </fieldset></aside>
  </>;
}

function Panel({ title, children }) {
  return <details className="studio-panel" open><summary>{title}</summary><div>{children}</div></details>;
}

function Slider({ label, value, unit = "", onChange, ...range }) {
  return <label className="studio-slider"><span>{label}<output>{value}{unit}</output></span><input type="range" {...range} value={value} onChange={(event) => onChange(Number(event.target.value))} /></label>;
}
