import { useEffect, useState } from "react";
import { PageTitle } from "./AdminShared.jsx";

const when = (value) => value ? new Date(value).toLocaleString("en-GB", { dateStyle: "medium", timeStyle: "short" }) : "";
const STATUS = { Sent: ["Accepted", "positive"], Pending: ["Waiting", "warning"], Failed: ["Failed", "danger"] };

export default function NotificationsView({ data, api, onRefresh, onNotice }) {
  const [business, setBusiness] = useState(null);
  const [recipient, setRecipient] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  // An email that has not been tried yet goes out within seconds, so check again for the result.
  const hasNew = data?.messages.some((item) => item.status === "Pending" && item.attempts === 0) && data.status.configured;
  useEffect(() => {
    if (!hasNew) return undefined;
    const id = window.setTimeout(onRefresh, 4000);
    return () => window.clearTimeout(id);
  }, [data, hasNew, onRefresh]);
  const title = <PageTitle eyebrow="WHAT CUSTOMERS HEAR FROM YOU" title="Emails" description="See every email the platform sends, retry failures and send yourself a test." action={<button className="admin-secondary-button" onClick={onRefresh}>Refresh</button>} />;
  if (!data) return title;
  const { status, messages } = data;
  const run = async (action, notice) => {
    setBusy(true);
    setError("");
    try { await action(); onNotice(notice); await onRefresh(); }
    catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  const sendTest = (event) => {
    event.preventDefault();
    run(() => api("/api/v1/admin/notifications/test", { method: "POST", body: JSON.stringify({ recipient }) }), `Test queued for ${recipient}. The mail server’s answer appears below in a few seconds.`);
  };
  const saveBusiness = (event) => {
    event.preventDefault();
    run(() => api("/api/v1/admin/notifications/settings", { method: "PUT", body: JSON.stringify({ businessEmail: business }) }), "Business alert address saved.");
  };
  return <>{title}
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    {!status.configured && <div className="admin-alert error" role="alert">Emails are waiting. Add these API settings and restart the API: {status.missingSettings.join(", ")}.</div>}
    {!status.linksArePublic && <div className="setup-hint"><strong>Links in emails only work on this computer</strong><span>Set Frontend:BaseUrl to your public website address before real customers order. Until then, emails show the page address as text without a clickable link.</span></div>}
    <div className="email-tools">
      <form className="admin-panel" onSubmit={sendTest}><h2>Send a test</h2><p>Uses the same path as order emails. Sender: {status.fromAddress || "not set"}.</p>
        <label>Send to<input type="email" required value={recipient} onChange={(event) => setRecipient(event.target.value)} /></label>
        <button className="admin-primary-button compact" disabled={busy || !status.configured}>Send test</button></form>
      <form className="admin-panel" onSubmit={saveBusiness}><h2>Business alerts</h2><p>New orders, payments, proof decisions and Travel Book submissions go to this address.</p>
        <label>Alert address<input type="email" value={business ?? status.businessEmail ?? ""} onChange={(event) => setBusiness(event.target.value)} /></label>
        <button className="admin-primary-button compact" disabled={busy || business === null}>Save address</button></form>
    </div>
    <section className="admin-panel table-panel"><div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>EMAIL</th><th>TO</th><th>CREATED</th><th>STATUS</th><th /></tr></thead><tbody>
      {messages.map((item) => <tr key={item.id}><td><strong>{item.subject}</strong><small>{item.kind}</small></td><td>{item.recipient}</td><td>{when(item.createdAt)}</td>
        <td><span className={`status-chip ${STATUS[item.status][1]}`}>{STATUS[item.status][0]}</span><small className="email-detail">{item.status === "Sent" ? `${when(item.sentAt)} ${item.serverResponse || ""}` : item.lastError ? `${item.lastError} Tried ${item.attempts} ${item.attempts === 1 ? "time" : "times"}.${item.status === "Pending" ? ` Next try ${when(item.nextAttemptAt)}.` : ""}` : ""}</small></td>
        <td>{item.status !== "Sent" && item.attempts > 0 && <button className="row-action" disabled={busy} onClick={() => run(() => api(`/api/v1/admin/notifications/${item.id}/retry`, { method: "POST" }), "The email will be tried again now.")}>Retry</button>}</td></tr>)}
    </tbody></table>{!messages.length && <div className="admin-empty"><strong>No emails yet</strong><p>Send a test to check the connection.</p></div>}</div></section>
    <p className="admin-footnote">“Accepted” means the mail server took the email. The recipient’s provider can still place it in spam or refuse it later, so check a test inbox at each provider your customers use.</p>
  </>;
}
