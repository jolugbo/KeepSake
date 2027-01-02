import { useCallback, useEffect, useRef, useState } from "react";
import PhotographerInvites from "./PhotographerInvites.jsx";
import PhotoImage from "./PhotoImage.jsx";
import AddPhotos from "./AddPhotos.jsx";
import WordDocuments from "./WordDocuments.jsx";
import { downloadPhoto, isSmall, printSize } from "./photo-files.js";
import { apiRequest, orderLink } from "./session.js";
import "./photo-library.css";

const PENDING = 0, APPROVED = 1, REJECTED = 2;
const FILTERS = [
  ["all", "All", (photo) => photo.status !== REJECTED],
  ["review", "Guest photos to review", (photo) => photo.guestUploaded && photo.status === PENDING],
  ["mine", "Uploaded by you", (photo) => !photo.guestUploaded && !photo.photographerName],
  ["photographer", "From photographers", (photo) => photo.photographerName],
  ["guests", "From guests", (photo) => photo.guestUploaded && photo.status === APPROVED],
  ["todo", "Waiting for editing", (photo) => photo.needsEditing],
  ["edited", "Edited", (photo) => photo.editedAt && !photo.needsEditing],
  ["small", "Small for print", (photo) => isSmall(photo) && photo.status !== REJECTED],
  ["rejected", "Rejected", (photo) => photo.status === REJECTED],
];

/** The owner's photos for one event ("events") or one order ("orders"): upload, sort, give instructions, compare edits. */
export default function PhotoLibrary({ scope, id, closed = false, paid = true }) {
  const [documents, setDocuments] = useState([]);
  const [photos, setPhotos] = useState(null);
  const [filter, setFilter] = useState("all");
  const [openId, setOpenId] = useState("");
  const [error, setError] = useState("");
  const load = useCallback(async () => {
    try {
      const result = await apiRequest(`/api/v1/photos/${scope}/${id}`);
      setPhotos(result.photos);
      setDocuments(result.documents);
      setError("");
    } catch (requestError) { setError(requestError.message); }
  }, [scope, id]);
  useEffect(() => { load(); }, [load]);

  const replace = (next) => setPhotos((current) => current.map((photo) => photo.id === next.id ? next : photo));
  const remove = (photoId) => { setOpenId(""); setPhotos((current) => current.filter((photo) => photo.id !== photoId)); };
  const review = async (photo, approved) => {
    try { replace(await apiRequest(`/api/v1/photos/${photo.id}/approval?approved=${approved}`, { method: "POST" })); }
    catch (requestError) { setError(requestError.message); }
  };
  if (!photos) return error ? <div className="store-alert" role="alert">{error}</div> : <p className="account-muted">Loading photos…</p>;
  const studio = (photoId) => {
    const query = new URLSearchParams({ ...(orderLink() ? { token: orderLink() } : {}), ...(photoId ? { photo: photoId } : {}) }).toString();
    return `/photo-studio/${scope === "events" ? "event/" : ""}${id}${query ? `?${query}` : ""}`;
  };
  const shown = photos.filter(FILTERS.find(([key]) => key === filter)[2]);
  const open = photos.find((photo) => photo.id === openId);
  return <div className="photo-library">
    {!closed && <AddPhotos scope={scope} id={id} onPhoto={(photo) => setPhotos((current) => [photo, ...current])} onDocument={(item) => setDocuments((current) => [item, ...current])} />}
    {!closed && paid && <PhotographerInvites scope={scope} id={id} />}
    {error && <div className="store-alert" role="alert">{error}</div>}
    <WordDocuments documents={documents} onDeleted={closed ? undefined : (documentId) => setDocuments((current) => current.filter((item) => item.id !== documentId))} />
    {!closed && photos.some((photo) => photo.status === APPROVED) && <div className="photo-studio-link"><a className="account-button" href={studio()}>Open photo studio</a><span className="account-muted">Edit photos yourself, or leave them to your designer.</span></div>}
    {photos.some((photo) => photo.editedAt && photo.editsLocked) && <p className="account-note"><strong>Your edits are saved</strong>You can download edited photos once the deposit is paid. Until then you see a small preview.</p>}
    {photos.length > 0 && <div className="photo-filters" role="group" aria-label="Filter photos">{FILTERS.map(([key, label, test]) => {
      const count = photos.filter(test).length;
      return (count > 0 || key === "all" || key === filter) && <button key={key} type="button" aria-pressed={filter === key} onClick={() => setFilter(key)}>{label} ({count})</button>;
    })}</div>}
    {shown.length > 0 ? <ul className="photo-grid">{shown.map((photo) => <li key={photo.id}>
      <button type="button" className="photo-open" onClick={() => setOpenId(photo.id)} aria-label={`Open ${photo.fileName}`}>
        <PhotoImage photo={photo} version={photo.editedAt && !photo.needsEditing ? "edited-preview" : "preview"} alt="" />
        <PhotoState photo={photo} />
      </button>
      {photo.guestUploaded && photo.status === PENDING
        ? <div className="photo-review"><button className="account-button" type="button" onClick={() => review(photo, true)}>Approve</button><button className="account-button" type="button" onClick={() => review(photo, false)}>Reject</button></div>
        : <><p className="photo-caption">{photo.editNote || (photo.status === APPROVED && !photo.editedAt ? "No request yet" : photo.fileName)}</p>
          {!closed && photo.status === APPROVED && <div className="photo-card-actions"><a href={studio(photo.id)} aria-label={`Edit ${photo.fileName} yourself`}>Edit</a><button type="button" aria-label={`Write a request for ${photo.fileName}`} onClick={() => setOpenId(photo.id)}>{photo.editNote ? "Change request" : "Add request"}</button></div>}</>}
    </li>)}</ul> : <p className="account-muted">{photos.length ? "No photos match this filter." : "No photos yet."}</p>}
    {open && <PhotoDialog key={open.id} photo={open} studio={closed ? "" : studio(open.id)} onClose={() => setOpenId("")} onSaved={replace} onDeleted={remove} />}
  </div>;
}

export function PhotoState({ photo }) {
  const [tone, label] = photo.status === PENDING ? ["wait", "To review"]
    : photo.status === REJECTED ? ["off", "Rejected"]
      : photo.needsEditing ? ["wait", photo.editedAt ? "New change asked" : "To edit"]
        : photo.editedAt ? ["done", "Edited"] : ["off", "Use as it is"];
  return <span className="photo-tags"><i className={`photo-tag ${tone}`}>{label}</i>{isSmall(photo) && <i className="photo-tag warn">Small</i>}</span>;
}

function PhotoDialog({ photo, studio, onClose, onSaved, onDeleted }) {
  const dialog = useRef(null);
  const [note, setNote] = useState(photo.editNote || "");
  const [version, setVersion] = useState(photo.editedAt ? "edited" : "original");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const reviewed = photo.status === APPROVED;
  const locked = version === "edited" && photo.editsLocked;
  useEffect(() => { dialog.current.showModal(); }, []);
  const run = async (action) => {
    setBusy(true);
    setError("");
    try { await action(); } catch (requestError) { setError(requestError.message); setBusy(false); }
  };
  const save = (needsEditing) => run(async () => {
    onSaved(await apiRequest(`/api/v1/photos/${photo.id}`, { method: "PUT", body: JSON.stringify({ editNote: note, needsEditing }) }));
    onClose();
  });
  const remove = () => window.confirm("Delete this photo? Its edited version is deleted too.") && run(async () => {
    await apiRequest(`/api/v1/photos/${photo.id}`, { method: "DELETE" });
    onDeleted(photo.id);
  });
  return <dialog className="photo-dialog" ref={dialog} onClose={onClose} aria-label={photo.fileName}>
    <div className="account-card-head"><h3>{photo.fileName}</h3><button className="account-button" type="button" onClick={onClose}>Close</button></div>
    {photo.editedAt && <div className="photo-filters" role="group" aria-label="Version">{[["edited", "Edited"], ["original", "Original"]].map(([key, label]) => <button key={key} type="button" aria-pressed={version === key} onClick={() => setVersion(key)}>{label}</button>)}</div>}
    {locked ? <div className="photo-locked" onContextMenu={(event) => event.preventDefault()}><PhotoImage photo={photo} version="edited-preview" /></div> : <PhotoImage key={version} photo={photo} version={version} />}
    {locked && <p className="account-note">This is a small preview. Pay the deposit to download your edited photo at full size.</p>}
    {photo.editedAt && <p className="account-muted">{photo.editedByCustomer ? "You edited this photo." : "Your designer edited this photo."}</p>}
    {photo.photographerName && <p className="account-muted">Uploaded by {photo.photographerName}, photographer.</p>}
    <p className="account-muted">{photo.width ? `${photo.width} × ${photo.height} pixels. Prints sharply up to about ${printSize(photo)}.` : "The size of this photo is not known."}{isSmall(photo) ? " That is small: if you have the original from the camera or phone, upload that instead." : ""}</p>
    {reviewed && <label>What should we do to this photo?<textarea rows="3" maxLength="1000" value={note} onChange={(event) => setNote(event.target.value)} /></label>}
    {error && <div className="store-alert" role="alert">{error}</div>}
    <div className="account-actions">
      {reviewed && <button className="store-button" type="button" disabled={busy || (photo.needsEditing && note === (photo.editNote || ""))} onClick={() => save(true)}>{photo.needsEditing ? "Save instructions" : photo.editedAt ? "Ask for another change" : "Ask for editing"}</button>}
      {reviewed && photo.needsEditing && <button className="account-button" type="button" disabled={busy} onClick={() => save(false)}>{photo.editedAt ? "The edit is fine" : "No editing needed"}</button>}
      {reviewed && studio && <a className="account-button" href={studio}>Edit it yourself</a>}
      <button className="account-button" type="button" disabled={busy || locked} onClick={() => downloadPhoto(photo, version).catch((requestError) => setError(requestError.message))}>Download</button>
      {!photo.guestUploaded && <button className="account-button" type="button" disabled={busy} onClick={remove}>Delete</button>}
    </div>
  </dialog>;
}
