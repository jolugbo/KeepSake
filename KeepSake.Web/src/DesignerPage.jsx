import { useCallback, useEffect, useState } from "react";
import { Profile } from "./AccountPage.jsx";
import PhotoImage from "./PhotoImage.jsx";
import { PhotoState } from "./PhotoLibrary.jsx";
import WordDocuments from "./WordDocuments.jsx";
import ProofFile from "./ProofFile.jsx";
import { MARGIN_TEXT, PRINT_SPEC, TRIM_TEXT } from "./print-spec.js";
import { Shell } from "./Storefront.jsx";
import { apiRequest, clearSession, getSession, goToLogin, homeFor, isDesigner, signOut } from "./session.js";
import { formatDate as date } from "./order-steps.js";
import "./account.css";
import "./order-page.css";

const latestOf = (job) => job.items.map((item) => item.proofs[0]);
/** Each job sits in the first group that fits, so work the designer has to do always comes before waiting. */
const GROUPS = [
  ["Changes requested", (job) => job.canUpload && latestOf(job).some((proof) => proof?.status === "RevisionRequested")],
  ["To design", (job) => job.canUpload && !job.waitingForContent && latestOf(job).some((proof) => !proof)],
  ["With the customer", (job) => job.canUpload],
  ["Approved", () => true],
];
const groupOf = (job) => GROUPS.findIndex(([, test]) => test(job));
const dueTime = (job) => new Date(job.proofDeadline || job.eventDate || "9999-01-01").getTime();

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
        : jobs.length ? GROUPS.map(([name], index) => {
          const group = jobs.filter((job) => groupOf(job) === index).sort((a, b) => dueTime(a) - dueTime(b));
          return group.length > 0 && <section className="job-group" key={name}><h2>{name} <span>({group.length})</span></h2>{group.map((job) => <Job key={job.id} job={job} done={index === 3} onChange={load} />)}</section>;
        })
          : <section className="account-card"><h2>No jobs yet.</h2><p className="account-muted">We’ll email you when an order is assigned to you.</p></section>}
  </main></Shell>;
}

function Job({ job, done, onChange }) {
  const [open, setOpen] = useState(!done);
  const toEdit = job.photos.filter((photo) => photo.needsEditing).length;
  const late = job.proofDeadline && !done && new Date(job.proofDeadline) < new Date();
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{job.eventName || job.customerName}</h2><p className="account-muted">Order {job.orderNumber} for {job.customerName}.{job.eventDate ? ` Event: ${date(job.eventDate)}.` : ""} {job.proofDeadline && <span className={late ? "job-late" : ""}>Proof due: {date(job.proofDeadline)}{late ? ", late" : ""}.</span>}</p></div>
      {done && <button className="account-button" type="button" onClick={() => setOpen(!open)}>{open ? "Hide" : "Show"}</button>}</div>
    {open && <>
      {job.waitingForContent && <p className="account-note">The customer is still sending photos and text. We will email you when they say they are done.</p>}
      {job.contentText && <details><summary>Text from the customer</summary><p className="account-note">{job.contentText}</p></details>}
      <WordDocuments documents={job.documents} />
      {job.photos.length > 0 ? <><div className="account-card-head"><h3>Photos ({job.photos.length}{toEdit ? `, ${toEdit} to edit` : ""})</h3><a className="account-button" href={`/photo-studio/${job.id}`}>Open photo studio</a></div>
        <div className="photo-strip">{job.photos.slice(0, 12).map((photo) => <a key={photo.id} href={`/photo-studio/${job.id}?photo=${photo.id}`} aria-label={`Edit ${photo.fileName}`}><PhotoImage photo={photo} version={photo.editedAt ? "edited-preview" : "preview"} alt="" /><PhotoState photo={photo} /></a>)}</div></>
        : <p className="account-muted">The customer has not uploaded photos for this order yet.</p>}
      {job.items.map((item) => <JobProduct key={item.id} job={job} item={item} onChange={onChange} />)}
    </>}
  </section>;
}

const PROOF_STATE = { Uploaded: "With the customer", Approved: "Approved", RevisionRequested: "Changes requested" };

/** One product of an order. Each has its own proofs. */
function JobProduct({ job, item, onChange }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [viewing, setViewing] = useState(false);
  const latest = item.proofs[0];
  const upload = async (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    const body = new FormData(form);
    body.append("itemId", item.id);
    setBusy(true);
    setError("");
    try {
      await apiRequest(`/api/v1/proofs/orders/${job.id}`, { method: "POST", body });
      form.reset();
      await onChange();
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  return <div className="job-product">
    <div className="account-card-head"><h3>{item.productName}{item.options?.[0]?.name ? `, ${item.options[0].name}` : ""} × {item.quantity}</h3><span className="account-chip">{latest ? PROOF_STATE[latest.status] : "First proof needed"}</span></div>
    {latest?.generalComment && <p className="account-note"><strong>Customer comment on proof {latest.revisionNumber}</strong>{latest.generalComment}</p>}
    {latest && <details open={viewing} onToggle={(event) => setViewing(event.currentTarget.open)}><summary>View proof {latest.revisionNumber}, sent {date(latest.createdAt)}</summary>{viewing && <ProofFile proof={latest} />}</details>}
    {job.canUpload && latest?.status !== "Approved" && <details open={latest?.status !== "Uploaded"}><summary>{latest ? "Send a new proof" : "Send the first proof"}</summary><form className="proof-decision" onSubmit={upload}>
      <label>Proof file<input name="uploadFile" type="file" accept="application/pdf,image/jpeg,image/png,image/webp" required /><small>PDF, JPEG, PNG or WebP, up to 50 MB. Set up the artwork for print as A4 portrait, {TRIM_TEXT} trim, {MARGIN_TEXT}, CMYK, {PRINT_SPEC.textDpi} dpi. The printer takes PDF or CorelDRAW.</small></label>
      <label>Note to the customer (optional)<textarea name="note" rows="3" maxLength="2000" /></label>
      {error && <div className="store-alert" role="alert">{error}</div>}
      <button className="store-button" disabled={busy}>{busy ? "Uploading…" : "Upload and email the customer"}</button>
    </form></details>}
  </div>;
}
