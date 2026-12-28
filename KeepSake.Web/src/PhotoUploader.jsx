import { useEffect, useRef, useState } from "react";
import { loadImage, makePreview } from "./photo-files.js";
import "./photo-library.css";

const MAX_BYTES = 50 * 1024 * 1024;

/** Uploads many photos, two at a time, each with a small preview made here. The caller sends the form. */
export default function PhotoUploader({ send, withNote = false }) {
  const [note, setNote] = useState("");
  const [progress, setProgress] = useState(null);
  const [failed, setFailed] = useState([]);
  const [over, setOver] = useState(false);
  const input = useRef(null);
  const busy = progress && progress.done < progress.total;
  useEffect(() => {
    if (!busy) return undefined;
    const warn = (event) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [busy]);

  const uploadOne = async (file) => {
    if (file.size > MAX_BYTES) throw new Error("larger than 50 MB");
    const form = new FormData();
    form.append("uploadFile", file);
    const preview = await loadImage(file).then(makePreview).catch(() => null);
    if (preview) form.append("preview", preview, "preview.jpg");
    if (note.trim()) form.append("editNote", note.trim());
    await send(form);
  };
  const upload = async (files) => {
    if (!files.length || busy) return;
    const queue = [...files];
    const errors = [];
    setFailed([]);
    setProgress({ done: 0, total: queue.length, failed: 0 });
    const worker = async () => {
      for (let file = queue.shift(); file; file = queue.shift()) {
        try { await uploadOne(file); }
        catch (requestError) { errors.push({ file, reason: requestError.message }); }
        setProgress((current) => ({ ...current, done: current.done + 1, failed: errors.length }));
      }
    };
    await Promise.all([worker(), worker()]);
    setFailed(errors);
    if (!errors.length) setNote("");
    if (input.current) input.current.value = "";
  };
  return <div className={`photo-uploader${over ? " is-over" : ""}`}
    onDragOver={(event) => { event.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
    onDrop={(event) => { event.preventDefault(); setOver(false); upload(event.dataTransfer.files); }}>
    {withNote && <label>What should we do to these photos? (optional)
      <textarea rows="2" maxLength="1000" value={note} disabled={busy} onChange={(event) => setNote(event.target.value)} placeholder="For example: brighten the faces and crop out the exit sign." />
      <small>This goes with every photo in the batch. You can change it for each photo afterwards.</small></label>}
    <div className="photo-uploader-row">
      <label className={`store-button photo-pick${busy ? " is-busy" : ""}`}>{busy ? `Uploading ${progress.done + 1} of ${progress.total}…` : "Choose photos"}
        <input ref={input} type="file" multiple accept="image/jpeg,image/png,image/webp" disabled={busy} onChange={(event) => upload(event.target.files)} /></label>
      <span className="account-muted">or drop them here. JPEG, PNG or WebP, up to 50 MB each.</span></div>
    {progress && <p className="account-muted" role="status">{busy ? "Keep this page open until the upload finishes." : `${progress.total - progress.failed} of ${progress.total} uploaded.`}</p>}
    {failed.length > 0 && <div className="store-alert" role="alert">{failed.map(({ file, reason }, index) => <div key={index}><strong>{file.name}</strong>: {reason}</div>)}
      <button className="account-button" type="button" onClick={() => upload(failed.map(({ file }) => file))}>Try these again</button></div>}
  </div>;
}
