import { useEffect, useRef, useState } from "react";
import { canvasBlob, isSmall, loadImage, makePreview, scaledCanvas } from "./photo-files.js";
import { apiRequest } from "./session.js";
import { MAX_GENERAL, MAX_NOTE, readWordDocument } from "./word-document.js";

const MAX_BYTES = 50 * 1024 * 1024;
const MAX_DOCUMENT_BYTES = 100 * 1024 * 1024;
const ACCEPTED = ["image/jpeg", "image/png", "image/webp"];
const SUGGESTIONS = ["Brighten the faces", "Remove people in the background", "Crop closer", "Fix the colours", "Make it black and white"];
const WORD_TYPES = ".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document";
const isDocument = (file) => /\.(docx?|dotx?|rtf|odt|pages)$/i.test(file.name);
const addTo = (note, text) => (note.trim() ? `${note.trim().replace(/([^.!?])$/, "$1.")} ${text}.` : `${text}.`).slice(0, MAX_NOTE);
let nextKey = 0;

/** Runs the work for every item, two at a time. */
const twoAtATime = (items, work) => {
  const queue = [...items];
  const worker = async () => { for (let item = queue.shift(); item; item = queue.shift()) await work(item); };
  return Promise.all([worker(), worker()]);
};

/**
 * Step one picks photos or a Word document. Step two shows every photo with its own request, to check before sending.
 * Nothing leaves the browser before the customer presses Send.
 */
export default function AddPhotos({ scope, id, onPhoto, onDocument }) {
  const [items, setItems] = useState([]);
  const [documents, setDocuments] = useState([]);
  const [shared, setShared] = useState("");
  const [active, setActive] = useState("");
  const [reading, setReading] = useState("");
  const [sending, setSending] = useState(null);
  const [message, setMessage] = useState({ error: "", done: "" });
  const [over, setOver] = useState(false);
  const urls = useRef([]);
  const tray = useRef(null);
  const mounted = useRef(true);
  const waiting = items.length + documents.length > 0;
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; urls.current.forEach((url) => URL.revokeObjectURL(url)); };
  }, []);
  useEffect(() => {
    if (!waiting) return undefined;
    const warn = (event) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [waiting]);

  const change = (key, next) => setItems((current) => current.map((item) => item.key === key ? { ...item, ...next } : item));
  const changeDocument = (key, next) => setDocuments((current) => current.map((item) => item.key === key ? { ...item, ...next } : item));

  const prepare = async (item) => {
    try {
      const image = await loadImage(item.file);
      // Word can hold kinds of pictures that photo software does not use. They become PNG files without loss.
      const file = ACCEPTED.includes(item.file.type) ? item.file
        : new File([await canvasBlob(scaledCanvas(image), "image/png")], item.file.name.replace(/\.\w+$/, ".png"), { type: "image/png" });
      if (file.size > MAX_BYTES) throw new Error("This photo is larger than 50 MB.");
      const preview = await makePreview(image);
      if (!mounted.current) return;
      const url = URL.createObjectURL(preview);
      urls.current.push(url);
      change(item.key, { file, preview, url, width: image.naturalWidth, height: image.naturalHeight, state: "ready" });
    } catch (problem) {
      change(item.key, { state: "unreadable", problem: problem.message.startsWith("This photo") ? problem.message : "We can’t read this file. Use a JPEG, PNG or WebP photo." });
    }
  };

  const add = async (files) => {
    const chosen = [...files];
    if (!chosen.length || sending || reading) return;
    setMessage({ error: "", done: "" });
    const errors = [];
    let fresh = chosen.filter((file) => !isDocument(file)).map((file) => ({ file, note: shared }));
    for (const file of chosen.filter(isDocument)) {
      setReading(file.name);
      try {
        if (file.size > MAX_DOCUMENT_BYTES) throw new Error("Word documents can be up to 100 MB.");
        const { general, photos, skipped } = await readWordDocument(file);
        nextKey += 1;
        setDocuments((current) => [...current, { key: `d${nextKey}`, file, note: general, found: photos.length, skipped }]);
        fresh = [...fresh, ...photos];
      } catch (problem) { errors.push(`${file.name}: ${problem.message}`); }
    }
    setReading("");
    if (errors.length) setMessage({ error: errors.join(" "), done: "" });
    const added = fresh.map((item) => { nextKey += 1; return { ...item, key: `p${nextKey}`, state: "reading" }; });
    setItems((current) => [...current, ...added]);
    window.setTimeout(() => tray.current?.scrollIntoView({ block: "start", behavior: "smooth" }), 50);
    await twoAtATime(added, prepare);
  };
  const clear = () => {
    urls.current.forEach((url) => URL.revokeObjectURL(url));
    urls.current = [];
    setItems([]);
    setDocuments([]);
    setShared("");
  };

  const send = async () => {
    const photos = items.filter((item) => item.state === "ready" || item.state === "failed");
    const total = photos.length + documents.length;
    let failed = 0;
    setMessage({ error: "", done: "" });
    setSending({ done: 0, total });
    const step = () => setSending((current) => ({ ...current, done: current.done + 1 }));
    for (const item of documents) {
      const form = new FormData();
      form.append("uploadFile", item.file);
      form.append("note", item.note.trim());
      try {
        onDocument(await apiRequest(`/api/v1/photos/${scope}/${id}/documents`, { method: "POST", body: form }));
        setDocuments((current) => current.filter(({ key }) => key !== item.key));
      } catch (problem) { failed += 1; changeDocument(item.key, { problem: problem.message }); }
      step();
    }
    await twoAtATime(photos, async (item) => {
      change(item.key, { state: "sending", problem: "" });
      const form = new FormData();
      form.append("uploadFile", item.file);
      form.append("preview", item.preview, "preview.jpg");
      if (item.note.trim()) form.append("editNote", item.note.trim());
      try {
        onPhoto(await apiRequest(`/api/v1/photos/${scope}/${id}`, { method: "POST", body: form }));
        setItems((current) => current.filter(({ key }) => key !== item.key));
      } catch (problem) { failed += 1; change(item.key, { state: "failed", problem: problem.message }); }
      step();
    });
    setSending(null);
    const unreadable = items.some((item) => item.state === "unreadable");
    if (!failed && !unreadable) clear();
    setMessage(failed ? { error: `${failed} of ${total} could not be sent. The reason is shown below. Press Send to try again.`, done: "" }
      : { error: "", done: `Sent. ${[photos.length && `${photos.length} ${photos.length === 1 ? "photo" : "photos"}`, documents.length && `${documents.length} Word ${documents.length === 1 ? "document" : "documents"}`].filter(Boolean).join(" and ")} added below.` });
  };

  const sendable = items.filter((item) => item.state === "ready" || item.state === "failed").length;
  const preparing = items.some((item) => item.state === "reading");
  const without = items.filter((item) => item.state !== "unreadable" && !item.note.trim()).length;
  const label = [sendable && `${sendable} ${sendable === 1 ? "photo" : "photos"}`, documents.length && (documents.length === 1 ? "the document" : `${documents.length} documents`)].filter(Boolean).join(" and ");
  return <div className="add-photos">
    <div className={`add-zone${over ? " is-over" : ""}`} onDragOver={(event) => { event.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
      onDrop={(event) => { event.preventDefault(); setOver(false); add(event.dataTransfer.files); }}>
      <Choice title="Photos" text="Pick your photos, then say what you want changed on each one. JPEG, PNG or WebP, up to 50 MB each." button={waiting ? "Add more photos" : "Choose photos"} accept={ACCEPTED.join(",")} primary={!waiting} disabled={Boolean(sending || reading)} onFiles={add} />
      <Choice title="Word document" text="Already put your photos and requests in Word? Upload the .docx file and we take them out for you." button="Choose a Word document" accept={WORD_TYPES} disabled={Boolean(sending || reading)} onFiles={add} />
      <p className="add-hint">You can also drop files here. In Word, write each request under its photo or beside it in a table. Word can shrink photos, so add the originals as well if you have them.</p>
    </div>
    {reading && <p className="account-muted" role="status">Reading {reading}…</p>}
    {message.error && <div className="store-alert" role="alert">{message.error}</div>}
    {message.done && <p className="auth-success" role="status">{message.done}</p>}
    {waiting && <section className="add-tray" ref={tray} aria-label="Check before sending">
      <div><h4>Check, then send</h4><p className="account-muted">Nothing is sent yet.{items.length > 0 ? " Say what you want changed on each photo. Leave it empty if you have no request." : ""}</p></div>
      {documents.map((item) => <div className="add-document" key={item.key}>
        <div className="account-card-head"><strong>{item.file.name}</strong><button type="button" className="add-remove" disabled={Boolean(sending)} onClick={() => setDocuments((current) => current.filter(({ key }) => key !== item.key))}>Leave out</button></div>
        <p className="account-muted">{item.found ? `We found ${item.found} ${item.found === 1 ? "photo" : "photos"}. Check that each request is with the right photo.` : "We found no photos in this document."} Your designer gets the document too.</p>
        {item.skipped > 0 && <p className="store-alert">{item.skipped} {item.skipped === 1 ? "picture" : "pictures"} in the document could not be read. Add {item.skipped === 1 ? "it" : "them"} with Choose photos.</p>}
        <label>Notes for all your photos<textarea rows={item.note ? 3 : 1} maxLength={MAX_GENERAL} value={item.note} disabled={Boolean(sending)} onChange={(event) => changeDocument(item.key, { note: event.target.value })} /></label>
        {item.problem && <p className="add-problem" role="alert">{item.problem}</p>}
      </div>)}
      {items.length > 1 && <details className="add-shared"><summary>Use the same request for every photo</summary>
        <label>Request<textarea rows="2" maxLength={MAX_NOTE} value={shared} disabled={Boolean(sending)} onChange={(event) => setShared(event.target.value)} /></label>
        <Suggestions onPick={(text) => setShared((current) => addTo(current, text))} />
        <div className="account-actions"><button type="button" className="account-button" disabled={!shared.trim() || without === 0} onClick={() => setItems((current) => current.map((item) => item.note.trim() ? item : { ...item, note: shared }))}>Fill the empty ones ({without})</button>
          <button type="button" className="account-button" disabled={!shared.trim()} onClick={() => setItems((current) => current.map((item) => ({ ...item, note: shared })))}>Use it for all {items.length}</button></div></details>}
      <ul className="add-list">{items.map((item) => <li key={item.key} className={item.state}>
        <div className="add-thumb">{item.url ? <img src={item.url} alt="" /> : <small>{item.state === "reading" ? "Reading…" : "No preview"}</small>}</div>
        <div className="add-fields">
          <div className="account-card-head"><span className="add-name">{item.file.name}</span><button type="button" className="add-remove" aria-label={`Remove ${item.file.name}`} disabled={Boolean(sending)} onClick={() => setItems((current) => current.filter(({ key }) => key !== item.key))}>Remove</button></div>
          {item.state !== "unreadable" && <textarea rows="2" maxLength={MAX_NOTE} aria-label={`What should we change on ${item.file.name}?`} placeholder="What should we change?" value={item.note} disabled={Boolean(sending)}
            onFocus={() => setActive(item.key)} onChange={(event) => change(item.key, { note: event.target.value })} />}
          {active === item.key && !sending && item.state !== "unreadable" && <Suggestions onPick={(text) => change(item.key, { note: addTo(item.note, text) })} />}
          {isSmall(item) && <small className="add-small">Small for print ({item.width} × {item.height}). Use the original photo if you have it.</small>}
          {item.state === "sending" && <small role="status">Sending…</small>}
          {item.problem && <p className="add-problem" role="alert">{item.problem}</p>}
        </div></li>)}</ul>
      <div className="add-send">
        {sending && <progress max={sending.total} value={sending.done} aria-label="Files sent" />}
        <button type="button" className="store-button" disabled={Boolean(sending) || preparing || !label} onClick={send}>{sending ? `Sending ${Math.min(sending.done + 1, sending.total)} of ${sending.total}…` : preparing ? "Reading your photos…" : label ? `Send ${label}` : "Nothing to send"}</button>
        <button type="button" className="account-button" disabled={Boolean(sending)} onClick={() => window.confirm("Clear this list? Nothing in it has been sent.") && clear()}>Clear the list</button>
        {sending && <span className="account-muted">Keep this page open until everything is sent.</span>}
      </div>
    </section>}
  </div>;
}

function Choice({ title, text, button, accept, primary = false, disabled, onFiles }) {
  return <div className="add-choice"><h4>{title}</h4><p>{text}</p>
    <label className={`${primary ? "store-button" : "account-button"} photo-pick${disabled ? " is-busy" : ""}${primary ? "" : " is-plain"}`}>{button}
      <input type="file" multiple accept={accept} disabled={disabled} onChange={(event) => { onFiles([...event.target.files]); event.target.value = ""; }} /></label></div>;
}

function Suggestions({ onPick }) {
  return <div className="add-suggestions" role="group" aria-label="Common requests">{SUGGESTIONS.map((text) => <button key={text} type="button" onClick={() => onPick(text)}>+ {text}</button>)}</div>;
}
