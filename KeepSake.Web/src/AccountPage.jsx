import { useCallback, useEffect, useState } from "react";
import { PasswordField } from "./AuthPages.jsx";
import PhotoLibrary from "./PhotoLibrary.jsx";
import ProofFile from "./ProofFile.jsx";
import { Shell } from "./Storefront.jsx";
import { apiRequest, clearSession, getSession, goToLogin, homeFor, isAdmin, isDesigner, saveSession, signOut } from "./session.js";
import "./account.css";

const money = (value, currency = "NGN") => new Intl.NumberFormat("en-NG", { style: "currency", currency, maximumFractionDigits: 2 }).format(Number(value) || 0);
const date = (value) => value ? new Date(value).toLocaleDateString("en-GB", { dateStyle: "medium" }) : "";
const STATUS = {
  PendingDeposit: "Waiting for deposit", DepositPaid: "Deposit paid", BalancePending: "Balance due", Paid: "Paid in full",
  InProduction: "In production", ReadyForPrint: "Ready for print", Completed: "Completed", Cancelled: "Cancelled",
};
const PROOF_STATUS = { Uploaded: "Waiting for your review", Approved: "Approved", RevisionRequested: "Changes requested" };

export default function AccountPage() {
  const [session, setSession] = useState(getSession);
  const [tab, setTab] = useState("orders");
  const [orders, setOrders] = useState(null);
  const [events, setEvents] = useState([]);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const isOwner = session?.roles.includes("Owner");

  const load = useCallback(async () => {
    try {
      const [me, mine, owned] = await Promise.all([
        apiRequest("/api/v1/auth/me"),
        apiRequest("/api/v1/orders/mine"),
        isOwner ? apiRequest("/api/v1/events") : [],
      ]);
      setSession((current) => current.emailConfirmed === me.emailConfirmed ? current : saveSession({ ...current, emailConfirmed: me.emailConfirmed }));
      setOrders(mine);
      setEvents(owned);
      setError("");
    } catch (requestError) {
      if (requestError.status === 401) { clearSession(); goToLogin(); return; }
      setError(requestError.message);
    }
  }, [isOwner]);

  useEffect(() => {
    if (!session) { goToLogin(); return; }
    if (isDesigner(session)) { window.location.replace(homeFor(session)); return; }
    load();
  }, []);

  if (!session || isDesigner(session)) return null;
  const waiting = (orders || []).filter(({ proofs }) => proofs[0]?.status === "Uploaded").length;
  const resend = async () => {
    try { setNotice((await apiRequest("/api/v1/auth/resend-verification", { method: "POST" })).message); }
    catch (requestError) { setError(requestError.message); }
  };

  return <Shell><main className="store-content account-page">
    <div className="account-head"><div><p className="store-kicker">YOUR ACCOUNT</p><h1>Hello, {session.fullName?.split(" ")[0] || "there"}.</h1></div>
      <div>{isAdmin(session) && <a href="/admin">Admin workspace</a>}<button className="store-text-button" type="button" onClick={signOut}>Sign out</button></div></div>
    {!session.emailConfirmed && <div className="account-banner"><div><strong>Confirm your email address</strong><span>We sent a link to {session.email}. Confirming it also brings in orders you placed before you had an account.</span></div><button className="account-button" type="button" onClick={resend}>Send the link again</button></div>}
    {notice && <p className="auth-success" role="status">{notice}</p>}
    {error && <div className="store-alert" role="alert">{error}</div>}
    <nav className="account-tabs" aria-label="Account sections">
      {[["orders", `Orders${waiting ? ` (${waiting} to review)` : ""}`], ...(isOwner ? [["events", "My events"]] : []), ["profile", "Profile"]].map(([id, label]) =>
        <button key={id} type="button" className={tab === id ? "active" : ""} aria-current={tab === id ? "page" : undefined} onClick={() => setTab(id)}>{label}</button>)}
    </nav>
    {tab === "orders" && <Orders orders={orders} events={events} onChange={load} />}
    {tab === "events" && <Events events={events} orders={orders || []} />}
    {tab === "profile" && <Profile session={session} onChange={setSession} />}
  </main></Shell>;
}

function Orders({ orders, events, onChange }) {
  if (!orders) return <p className="account-muted">Loading your orders…</p>;
  if (!orders.length) return <section className="account-card"><h2>No orders yet.</h2><p className="account-muted">Orders you place while signed in appear here, along with their proofs and payments.</p><a className="store-button" href="/shop">Explore keepsakes</a></section>;
  return orders.map(({ order, proofs, ...intake }) => <OrderCard key={order.id} order={order} proofs={proofs} intake={intake} events={events} onChange={onChange} />);
}

function OrderCard({ order, proofs, intake, events, onChange }) {
  const [busy, setBusy] = useState("");
  const [error, setError] = useState("");
  const paid = (purpose) => order.payments.some((payment) => payment.purpose === purpose && payment.status === "Successful");
  const due = order.status === "Cancelled" ? null : !paid("Deposit") ? ["Deposit", order.depositAmount] : !paid("Balance") && order.balanceAmount > 0 ? ["Balance", order.balanceAmount] : null;
  const receipts = order.payments.filter((payment) => payment.status === "Successful");
  const run = async (name, action) => {
    setBusy(name);
    setError("");
    try { await action(); } catch (requestError) { setError(requestError.message); setBusy(""); }
  };
  const pay = () => run("pay", async () => {
    const result = await apiRequest(`/api/v1/payments/orders/${order.id}/initialize`, { method: "POST", body: JSON.stringify({ purpose: due[0] === "Deposit" ? 0 : 1 }) });
    sessionStorage.removeItem("keepsake-current-tracking-token");
    window.location.assign(result.authorizationUrl);
  });
  const openBook = () => run("book", async () => {
    let id = order.travelBookId;
    if (!id) {
      const pageCount = order.items.flatMap((item) => item.options || []).find((option) => option.pageCount)?.pageCount || 24;
      id = (await apiRequest(`/api/v1/travel-books/orders/${order.id}`, { method: "POST", body: JSON.stringify({ title: (order.eventName ? `${order.eventName} Travel Book` : "My Travel Book").slice(0, 120), templateName: "classic", pageCount }) })).id;
    }
    window.location.assign(`/travel-books/${id}`);
  });
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{order.eventName || order.items[0]?.productName}</h2><p className="account-muted">Order {order.orderNumber}, placed {date(order.createdAt)}</p></div><span className="account-chip">{STATUS[order.status] || order.status}</span></div>
    <ul className="account-lines">{order.items.map((item, index) => <li key={index}><span>{item.productName}{item.options?.[0]?.name ? `, ${item.options[0].name}` : ""} × {item.quantity}</span><strong>{money(item.lineTotal)}</strong></li>)}
      <li><span>Order total</span><strong>{money(order.totalAmount)}</strong></li>
      {receipts.map((payment) => <li key={payment.reference}><span>{payment.purpose} paid {date(payment.createdAt)} <a href={`/receipt/${encodeURIComponent(payment.reference)}`}>Receipt</a></span><strong>{money(payment.amount, payment.currency)}</strong></li>)}</ul>
    {error && <div className="store-alert" role="alert">{error}</div>}
    {order.status !== "Cancelled" && <ContentIntake order={order} intake={intake} events={events} onChange={onChange} />}
    {proofs.length > 0 && <Proofs proofs={proofs} onChange={onChange} />}
    {(due || (order.hasTravelBook && order.status !== "Cancelled")) && <div className="account-actions">
      {due && <button className="store-button" type="button" disabled={Boolean(busy)} onClick={pay}>{busy === "pay" ? "Opening secure payment…" : `Pay ${due[0].toLowerCase()}, ${money(due[1])}`}</button>}
      {order.hasTravelBook && <button className="account-button" type="button" disabled={Boolean(busy) || !paid("Deposit")} onClick={openBook}>{!paid("Deposit") ? "Pay the deposit to design your book" : busy === "book" ? "Opening editor…" : "Open Travel Book editor"}</button>}
    </div>}
  </section>;
}

/** Everything the designer needs from the customer: the text, the event library to use, and photos for this order. */
function ContentIntake({ order, intake, events, onChange }) {
  const [open, setOpen] = useState(false);
  const [text, setText] = useState(intake.contentText || "");
  const [state, setState] = useState({ error: "", notice: "", busy: false });
  const closed = order.status === "Completed";
  const save = async (path, body, notice) => {
    setState({ error: "", notice: "", busy: true });
    try {
      await apiRequest(`/api/v1/orders/${order.id}/${path}`, { method: "PUT", body: JSON.stringify(body) });
      await onChange();
      setState({ error: "", notice, busy: false });
    } catch (requestError) { setState({ error: requestError.message, notice: "", busy: false }); }
  };
  return <details open={open} onToggle={(event) => { if (event.target === event.currentTarget) setOpen(event.currentTarget.open); }}><summary>Photos and text for your designer</summary>
    {open && <div className="content-intake">
      {state.error && <div className="store-alert" role="alert">{state.error}</div>}{state.notice && <p className="auth-success" role="status">{state.notice}</p>}
      {events.length > 0 && !intake.eventFixed && <label>Use the photo library of this event<select value={intake.eventId || ""} disabled={state.busy || closed} onChange={(event) => save("event", { eventId: event.target.value || null }, event.target.value ? "Your designer can now use this event’s photos." : "The event’s photos are no longer shared with this order.")}>
        <option value="">No event</option>{events.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>}
      <PhotoLibrary key={intake.eventId || "none"} scope="orders" id={order.id} closed={closed} />
      <form onSubmit={(event) => { event.preventDefault(); save("content", { text }, "Your text is saved."); }}>
        <label>Text for your keepsake<textarea rows="6" maxLength="20000" value={text} disabled={closed} onChange={(event) => setText(event.target.value)} placeholder="Your story, names as they should be printed, order of events, messages and thanks." /></label>
        <button className="account-button" disabled={state.busy || closed || text.trim() === (intake.contentText || "")}>Save text</button></form>
    </div>}
  </details>;
}

function Proofs({ proofs, onChange }) {
  const [latest, ...earlier] = proofs;
  const [comment, setComment] = useState("");
  const [checked, setChecked] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const decide = async (approved) => {
    if (approved && !window.confirm("Approve this proof? It will go to production as shown, and it cannot be changed afterwards.")) return;
    setBusy(true);
    setError("");
    try {
      await apiRequest(`/api/v1/proofs/${latest.id}/decision`, { method: "POST", body: JSON.stringify({ approved, comment: comment.trim() || null, checkedDetails: checked }) });
      setComment("");
      setChecked(false);
      await onChange();
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  return <div className="account-proof">
    <div className="account-card-head"><h3>Proof {latest.revisionNumber}</h3><span className="account-chip">{PROOF_STATUS[latest.status]}</span></div>
    {latest.designerNote && <p className="account-note"><strong>Note from your designer</strong>{latest.designerNote}</p>}
    <ProofFile proof={latest} />
    {latest.status === "Uploaded" ? <div className="proof-decision">
      <label>Comment<textarea rows="4" maxLength="2000" value={comment} onChange={(event) => setComment(event.target.value)} placeholder="List every change in one go, with page numbers." /></label>
      <label className="account-check"><input type="checkbox" checked={checked} onChange={(event) => setChecked(event.target.checked)} /> I have checked all names, spellings, dates and photos.</label>
      {error && <div className="store-alert" role="alert">{error}</div>}
      <div className="account-actions"><button className="store-button" type="button" disabled={busy || !checked} onClick={() => decide(true)}>Approve this proof</button><button className="account-button" type="button" disabled={busy || !comment.trim()} onClick={() => decide(false)}>Request changes</button></div>
    </div> : latest.generalComment && <p className="account-note"><strong>Your comment, {date(latest.decidedAt)}</strong>{latest.generalComment}</p>}
    {earlier.length > 0 && <details><summary>Earlier proofs ({earlier.length})</summary>{earlier.map((proof) => <p className="account-note" key={proof.id}><strong>Proof {proof.revisionNumber}, {PROOF_STATUS[proof.status].toLowerCase()}</strong>{proof.generalComment}</p>)}</details>}
  </div>;
}

function Events({ events, orders }) {
  if (!events.length) return <section className="account-card"><h2>No events yet.</h2><p className="account-muted">The DearMemory team sets up your event page and links it to {getSession()?.email}.</p></section>;
  return events.map((item) => <EventCard key={item.id} item={item} linked={orders.some(({ eventId }) => eventId === item.id)} />);
}

function EventCard({ item, linked }) {
  const [message, setMessage] = useState("");
  const published = item.status === 1;
  const guestUrl = `${window.location.origin}/event/${encodeURIComponent(item.guestCode)}`;
  const copy = () => navigator.clipboard.writeText(guestUrl).then(() => setMessage("Link copied."), () => setMessage("Select the link above to copy it."));
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{item.name}</h2><p className="account-muted">{date(item.eventDate)}</p></div><span className="account-chip">{["Being prepared", "Live", "Completed", "Cancelled"][item.status]}</span></div>
    {published ? <div className="account-link"><a href={guestUrl}>{guestUrl}</a><button className="account-button" type="button" onClick={copy}>Copy guest link</button></div> : <p className="account-muted">Your guest link appears here once the page is live.</p>}
    {message && <p className="account-muted" role="status">{message}</p>}
    <h3>Photo library</h3>
    <p className="account-muted">Upload the photos you want us to work on. Only you and our team see them. Photos from guests appear on the guest page once you approve them.{item.contentDeadline ? ` Please send everything by ${date(item.contentDeadline)}.` : ""}</p>
    {!linked && <p className="account-note">No order uses this library yet. To pass these photos to your designer, open the order under Orders and choose this event.</p>}
    <PhotoLibrary scope="events" id={item.id} closed={item.status > 1} />
  </section>;
}

export function Profile({ session, onChange }) {
  const [state, setState] = useState({ error: "", notice: "", busy: false });
  const submit = async (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    const { currentPassword, newPassword } = Object.fromEntries(new FormData(form));
    setState({ error: "", notice: "", busy: true });
    try {
      onChange(saveSession(await apiRequest("/api/v1/auth/change-password", { method: "POST", body: JSON.stringify({ currentPassword, newPassword }) })));
      form.reset();
      setState({ error: "", notice: "Your password was changed. Other devices were signed out.", busy: false });
    } catch (requestError) { setState({ error: requestError.message, notice: "", busy: false }); }
  };
  return <section className="account-card account-profile"><h2>Profile</h2>
    <ul className="account-lines account-details"><li><span>Name</span><strong>{session.fullName}</strong></li><li><span>Email</span><strong>{session.email}</strong></li></ul>
    <h3>Change your password</h3>
    <form onSubmit={submit}>
      {state.error && <div className="store-alert" role="alert">{state.error}</div>}{state.notice && <p className="auth-success" role="status">{state.notice}</p>}
      <label>Current password<input name="currentPassword" type="password" autoComplete="current-password" required /></label>
      <PasswordField label="New password" name="newPassword" />
      <button className="store-button" disabled={state.busy}>{state.busy ? "Saving…" : "Change password"}</button>
    </form></section>;
}
