import { useCallback, useEffect, useState } from "react";
import QRCode from "qrcode";
import { PasswordField } from "./AuthPages.jsx";
import PhotoLibrary from "./PhotoLibrary.jsx";
import { Shell } from "./Storefront.jsx";
import { apiRequest, clearSession, getSession, goToLogin, homeFor, isAdmin, isDesigner, saveSession, signOut } from "./session.js";
import { ORDER_ACTIONS, formatDate as date } from "./order-steps.js";
import "./account.css";
import "./order-page.css";

export default function AccountPage() {
  const [session, setSession] = useState(getSession);
  const [tab, setTab] = useState(() => new URLSearchParams(window.location.search).get("tab") === "events" ? "events" : "orders");
  const [orders, setOrders] = useState(null);
  const [events, setEvents] = useState([]);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const load = useCallback(async () => {
    try {
      const [me, mine, owned] = await Promise.all([
        apiRequest("/api/v1/auth/me"),
        apiRequest("/api/v1/orders/mine"),
        apiRequest("/api/v1/events"),
      ]);
      setSession((current) => current.emailConfirmed === me.emailConfirmed ? current : saveSession({ ...current, emailConfirmed: me.emailConfirmed }));
      setOrders(mine);
      setEvents(owned);
      setError("");
    } catch (requestError) {
      if (requestError.status === 401) { clearSession(); goToLogin(); return; }
      setError(requestError.message);
    }
  }, []);

  useEffect(() => {
    if (!session) { goToLogin(); return; }
    if (isDesigner(session)) { window.location.replace(homeFor(session)); return; }
    load();
  }, []);

  if (!session || isDesigner(session)) return null;
  const waiting = (orders || []).filter((order) => ORDER_ACTIONS[order.action].yours).length;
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
      {[["orders", `Orders${waiting ? ` (${waiting} need you)` : ""}`], ...(events.length || tab === "events" ? [["events", "My events"]] : []), ["profile", "Profile"]].map(([id, label]) =>
        <button key={id} type="button" className={tab === id ? "active" : ""} aria-current={tab === id ? "page" : undefined} onClick={() => setTab(id)}>{label}</button>)}
    </nav>
    {tab === "orders" && <Orders orders={orders} />}
    {tab === "events" && <Events events={events} orders={orders || []} />}
    {tab === "profile" && <Profile session={session} onChange={setSession} />}
  </main></Shell>;
}

function Orders({ orders }) {
  if (!orders) return <p className="account-muted">Loading your orders…</p>;
  if (!orders.length) return <section className="account-card"><h2>No orders yet.</h2><p className="account-muted">Orders you place while signed in appear here. Orders you placed with this email address appear once you have confirmed it.</p><a className="store-button" href="/shop">Explore keepsakes</a></section>;
  return orders.map((order) => {
    const action = ORDER_ACTIONS[order.action];
    return <section className={`account-card${action.yours ? " order-next is-yours" : ""}`} key={order.id}>
      <div className="account-card-head"><div><h2>{order.eventName || order.items[0]?.productName}</h2><p className="account-muted">Order {order.orderNumber}, placed {date(order.createdAt)}. {order.items.map((item) => `${item.productName} × ${item.quantity}`).join(", ")}</p></div><span className="account-chip">{order.statusName}</span></div>
      <div className="order-row"><p>{action.yours ? <strong>Your next step: {action.title.toLowerCase()}</strong> : action.title}</p>
        <a className={action.yours ? "store-button" : "account-button"} href={`/order/${order.id}`}>{action.button || "Open order"}</a></div>
    </section>;
  });
}

function Events({ events, orders }) {
  if (!events.length) return <section className="account-card"><h2>No events yet.</h2><p className="account-muted">The DearMemory team sets up your event page and links it to {getSession()?.email}.</p></section>;
  return events.map((item) => <EventCard key={item.id} item={item} linked={orders.some(({ eventId }) => eventId === item.id)} />);
}

function EventCard({ item, linked }) {
  const [message, setMessage] = useState("");
  const [qr, setQr] = useState("");
  const published = item.status === 1;
  const guestUrl = `${window.location.origin}/event/${encodeURIComponent(item.guestCode)}`;
  useEffect(() => {
    if (published) QRCode.toDataURL(guestUrl, { width: 1000, margin: 2, color: { dark: "#1F2A4D", light: "#ffffff" } }).then(setQr).catch(() => {});
  }, [published, guestUrl]);
  const copy = () => navigator.clipboard.writeText(guestUrl).then(() => setMessage("Link copied."), () => setMessage("Select the link above to copy it."));
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{item.name}</h2><p className="account-muted">{date(item.eventDate)}</p></div><span className="account-chip">{["Being prepared", "Live", "Completed", "Cancelled"][item.status]}</span></div>
    {published ? <div className="event-share">{qr && <img src={qr} alt={`QR code for the guest page of ${item.name}`} />}
      <div><h3>Invite your guests</h3><p className="account-muted">Print this code on your tables or share the link. Guests can add their photos, and order copies once you have approved your own design.</p>
        <div className="account-link"><a href={guestUrl}>{guestUrl}</a></div>
        <div className="account-actions">{qr && <a className="store-button" href={qr} download={`${item.name.replace(/[^a-z0-9]+/gi, "-").toLowerCase()}-qr-code.png`}>Download QR code</a>}<button className="account-button" type="button" onClick={copy}>Copy guest link</button></div></div></div> : <p className="account-muted">Your guest link appears here once the page is live.</p>}
    {message && <p className="account-muted" role="status">{message}</p>}
    <h3>Photo library</h3>
    <p className="account-muted">Upload the photos you want us to work on. Only you and our team see them. Photos from guests appear on the guest page once you approve them.{item.contentDeadline ? ` Please send everything by ${date(item.contentDeadline)}.` : ""}</p>
    {!linked && <p className="account-note">No order uses this library yet. To pass these photos to your designer, open the order and choose this event under Photos.</p>}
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
