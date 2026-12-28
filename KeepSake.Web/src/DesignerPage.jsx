import { useCallback, useEffect, useState } from "react";
import { Profile } from "./AccountPage.jsx";
import PhotoImage from "./PhotoImage.jsx";
import { PhotoState } from "./PhotoLibrary.jsx";
import ProofFile from "./ProofFile.jsx";
import { Shell } from "./Storefront.jsx";
import { apiRequest, clearSession, getSession, goToLogin, homeFor, isDesigner, signOut } from "./session.js";
import "./account.css";

const date = (value) => value ? new Date(value).toLocaleDateString("en-GB", { dateStyle: "medium" }) : "No date given";

function jobState(job) {
  const latest = job.proofs[0];
  if (!latest) return "First proof needed";
  if (latest.status === "RevisionRequested") return "Changes requested";
  return latest.status === "Approved" ? "Approved" : "With the customer";
}

export default function DesignerPage() {
  const [session, setSession] = useState(getSession);
  const [jobs, setJobs] = useState(null);
  const [tab, setTab] = useState("jobs");
  const [error, setError] = useState("");
  const load = useCallback(async () => {
    try { setJobs(await apiRequest("/api/v1/proofs/jobs")); setError(""); }
    catch (requestError) {
      if (requestError.status === 401) { clearSession(); goToLogin(); return; }
      setError(requestError.message);
    }
  }, []);
  useEffect(() => {
    if (!session) { goToLogin(); return; }
    if (!isDesigner(session)) { window.location.replace(homeFor(session)); return; }
    load();
  }, []);
  if (!session || !isDesigner(session)) return null;
  return <Shell><main className="store-content account-page">
    <div className="account-head"><div><p className="store-kicker">DESIGNER WORKSPACE</p><h1>Hello, {session.fullName?.split(" ")[0] || "there"}.</h1></div><div><button className="store-text-button" type="button" onClick={signOut}>Sign out</button></div></div>
    {error && <div className="store-alert" role="alert">{error}</div>}
    <nav className="account-tabs" aria-label="Workspace sections">{[["jobs", "My jobs"], ["profile", "Profile"]].map(([id, label]) => <button key={id} type="button" className={tab === id ? "active" : ""} onClick={() => setTab(id)}>{label}</button>)}</nav>
    {tab === "profile" ? <Profile session={session} onChange={setSession} />
      : !jobs ? !error && <p className="account-muted">Loading your jobs…</p>
        : jobs.length ? jobs.map((job) => <Job key={job.id} job={job} onChange={load} />)
          : <section className="account-card"><h2>No jobs yet.</h2><p className="account-muted">We’ll email you when an order is assigned to you.</p></section>}
  </main></Shell>;
}

function Job({ job, onChange }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [open, setOpen] = useState(false);
  const latest = job.proofs[0];
  const approved = latest?.status === "Approved";
  const toEdit = job.photos.filter((photo) => photo.needsEditing).length;
  const upload = async (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    setBusy(true);
    setError("");
    try {
      await apiRequest(`/api/v1/proofs/orders/${job.id}`, { method: "POST", body: new FormData(form) });
      form.reset();
      await onChange();
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{job.eventName || job.customerName}</h2><p className="account-muted">Order {job.orderNumber} for {job.customerName}. Event date: {date(job.eventDate)}</p></div><span className="account-chip">{jobState(job)}</span></div>
    <ul className="account-lines">{job.items.map((item, index) => <li key={index}><span>{item.productName}{item.options?.[0]?.name ? `, ${item.options[0].name}` : ""}</span><strong>× {item.quantity}</strong></li>)}</ul>
    {latest?.generalComment && <p className="account-note"><strong>Customer comment on proof {latest.revisionNumber}</strong>{latest.generalComment}</p>}
    {job.contentText && <details><summary>Text from the customer</summary><p className="account-note">{job.contentText}</p></details>}
    {job.photos.length > 0 ? <><div className="account-card-head"><h3>Photos ({job.photos.length}{toEdit ? `, ${toEdit} to edit` : ""})</h3><a className="store-button" href={`/photo-studio/${job.id}`}>Open photo studio</a></div>
      <div className="photo-strip">{job.photos.slice(0, 12).map((photo) => <a key={photo.id} href={`/photo-studio/${job.id}?photo=${photo.id}`} aria-label={`Edit ${photo.fileName}`}><PhotoImage photo={photo} version={photo.editedAt ? "edited-preview" : "preview"} alt="" /><PhotoState photo={photo} /></a>)}</div></>
      : <p className="account-muted">The customer has not uploaded photos for this order yet.</p>}
    {latest && <details open={open} onToggle={(event) => setOpen(event.currentTarget.open)}><summary>View proof {latest.revisionNumber}, sent {date(latest.createdAt)}</summary>{open && <ProofFile proof={latest} />}</details>}
    {!approved && <form className="proof-decision" onSubmit={upload}>
      <h3>{latest ? "Send a new proof" : "Send the first proof"}</h3>
      <label>Proof file<input name="uploadFile" type="file" accept="application/pdf,image/jpeg,image/png,image/webp" required /><small>PDF, JPEG, PNG or WebP, up to 50 MB. Set up the artwork for print as A4 portrait, 8.25 × 11.85 in trim, 1 mm bleed and safe margin, CMYK, 1200 dpi. The printer takes PDF or CorelDRAW.</small></label>
      <label>Note to the customer (optional)<textarea name="note" rows="3" maxLength="2000" /></label>
      {error && <div className="store-alert" role="alert">{error}</div>}
      <button className="store-button" disabled={busy}>{busy ? "Uploading…" : "Upload and email the customer"}</button>
    </form>}
  </section>;
}
