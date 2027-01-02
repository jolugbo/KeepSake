import { useCallback, useEffect, useState } from "react";
import PhotoLibrary from "./PhotoLibrary.jsx";
import ProofFile from "./ProofFile.jsx";
import { Shell } from "./Storefront.jsx";
import { apiRequest, clearSession, getSession, goToLogin, openOrderLink } from "./session.js";
import { ORDER_ACTIONS, formatDate, formatMoney } from "./order-steps.js";
import "./account.css";
import "./order-page.css";

const PROOF_STATUS = { Uploaded: "Waiting for your review", Approved: "Approved", RevisionRequested: "Changes requested" };

/** The one page for an order: /track?token=… from an email, or /order/{id} when signed in. */
export default function OrderPage() {
  const token = new URLSearchParams(window.location.search).get("token") || "";
  const id = window.location.pathname.startsWith("/order/") ? window.location.pathname.slice("/order/".length).replace(/\/$/, "") : "";
  const [data, setData] = useState(null);
  const [error, setError] = useState("");
  const load = useCallback(async () => {
    try {
      const result = await apiRequest(id ? `/api/v1/orders/mine/${encodeURIComponent(id)}` : `/api/v1/orders/track/${encodeURIComponent(token)}`);
      if (!id && result.order.signedIn) { window.location.replace(`/order/${result.order.id}`); return; }
      setData(result);
      setError("");
    } catch (requestError) {
      if (requestError.status === 401) { clearSession(); goToLogin(); return; }
      setError(requestError.message);
    }
  }, [id, token]);
  useEffect(() => {
    if (id && !getSession()) { goToLogin(); return undefined; }
    if (!id && !token) return undefined;
    openOrderLink(id ? "" : token);
    load();
    return () => openOrderLink("");
  }, [id, token, load]);

  if (!id && !token) return <Shell><FindOrder /></Shell>;
  if (error && !data) return <Shell><FindOrder problem={error} /></Shell>;
  if (!data) return <Shell><main className="store-content account-page"><p className="account-muted">Opening your order…</p></main></Shell>;
  return <Shell><Order order={data.order} canSignIn={data.canSignIn} token={id ? "" : token} onChange={load} /></Shell>;
}

function FindOrder({ problem }) {
  const [state, setState] = useState({ busy: false, error: "", sent: "" });
  const submit = async (event) => {
    event.preventDefault();
    const values = Object.fromEntries(new FormData(event.currentTarget));
    setState({ busy: true, error: "", sent: "" });
    try { setState({ busy: false, error: "", sent: (await apiRequest("/api/v1/orders/find", { method: "POST", body: JSON.stringify(values) })).message }); }
    catch (requestError) { setState({ busy: false, error: requestError.message, sent: "" }); }
  };
  return <main className="auth-page"><section className="auth-card">
    <p className="store-kicker">YOUR ORDER</p><h1>Find your order.</h1>
    {problem && <div className="store-alert" role="alert">{problem}</div>}
    <p className="auth-intro">Open the link in any of our emails about your order. If you can’t find one, we’ll send you a new link.</p>
    {state.sent ? <p className="auth-success" role="status">{state.sent} It can take a minute. Check your spam folder too.</p> : <form onSubmit={submit}>
      {state.error && <div className="store-alert" role="alert">{state.error}</div>}
      <label>Order number<input name="orderNumber" required autoComplete="off" placeholder="KS-20261228-…" /></label>
      <label>Email address you ordered with<input name="email" type="email" required autoComplete="email" /></label>
      <button className="store-button" disabled={state.busy}>{state.busy ? "Sending…" : "Email me a link"}</button></form>}
    <p className="auth-links"><a href={getSession() ? "/account" : "/login?next=/account"}>{getSession() ? "See all my orders" : "Sign in to see all your orders"}</a><a href="/help">Get help</a></p>
  </section></main>;
}

function Order({ order, canSignIn, token, onChange }) {
  const [busy, setBusy] = useState("");
  const [error, setError] = useState("");
  const action = ORDER_ACTIONS[order.action];
  const open = !["Cancelled", "Completed"].includes(order.status);
  const designing = ["WaitingForContent", "InDesign", "ProofReview"].includes(order.status);
  const receiptHref = (payment) => `/receipt/${encodeURIComponent(payment.reference)}${token ? `?token=${encodeURIComponent(token)}` : ""}`;
  const run = async (name, work) => {
    setBusy(name);
    setError("");
    try { await work(); } catch (requestError) { setError(requestError.message); setBusy(""); }
  };
  const pay = (purpose) => run("pay", async () => {
    const result = await apiRequest(`/api/v1/payments/orders/${order.id}/initialize`, { method: "POST", body: JSON.stringify({ purpose }) });
    // The page after the payment uses this to find its way back here.
    sessionStorage.setItem("keepsake-current-order", token ? `/track?token=${encodeURIComponent(token)}` : `/order/${order.id}`);
    window.location.assign(result.authorizationUrl);
  });
  const openBook = () => run("book", async () => {
    let id = order.travelBookId;
    if (!id) {
      const pageCount = order.items.find((item) => item.designKind === "Customer")?.options?.find((option) => option.pageCount)?.pageCount || 24;
      const title = (order.eventName ? `${order.eventName} Travel Book` : "My Travel Book").slice(0, 120);
      id = (await apiRequest(`/api/v1/travel-books/orders/${order.id}`, { method: "POST", body: JSON.stringify({ title, templateName: "classic", pageCount, trackingToken: token || null }) })).id;
    }
    window.location.assign(`/travel-books/${id}${token ? `?token=${encodeURIComponent(token)}` : `?order=${order.id}`}`);
  });
  const paid = order.payments.filter((payment) => payment.status === "Successful");
  // Photos can be added and edited before anything is paid. Copies of an event's keepsake need none.
  const early = order.action === "payDeposit" && (order.needsContent || order.hasTravelBook);
  useEffect(() => { if (window.location.hash === "#photos") document.getElementById("photos")?.scrollIntoView(); }, []);
  const reviewItems = order.items.filter((item) => item.proofs.length > 0);

  return <main className="store-content account-page order-page">
    <div className="account-head"><div><p className="store-kicker">ORDER {order.orderNumber}</p><h1>{order.eventName || order.items[0]?.productName}</h1></div>
      <div>{order.signedIn && <a href="/account">All my orders</a>}<a href="/help">Get help</a></div></div>
    {order.status !== "Cancelled" && <Progress steps={order.steps} />}

    <section className={`account-card order-next${action.yours ? " is-yours" : ""}`} aria-labelledby="next-step">
      <p className="order-next-label">{action.yours ? "Your next step" : "What happens now"}</p>
      <h2 id="next-step">{action.title}</h2><p>{action.text}</p>
      {error && <div className="store-alert" role="alert">{error}</div>}
      {order.action === "payDeposit" && <button className="store-button" type="button" disabled={Boolean(busy)} onClick={() => pay(0)}>{busy ? "Opening secure payment…" : `Pay ${formatMoney(order.depositAmount)} deposit`}</button>}
      {order.action === "payBalance" && <>
        <ul className="account-lines"><li><span>Balance for your products</span><strong>{formatMoney(order.balanceAmount)}</strong></li><li><span>Delivery</span><strong>{formatMoney(order.deliveryCost)}</strong></li>
          {paid.filter((payment) => payment.purpose === "Balance").map((payment) => <li key={payment.reference}><span>Already paid</span><strong>−{formatMoney(payment.amount)}</strong></li>)}
          <li><span>To pay now</span><strong>{formatMoney(order.balanceToPay)}</strong></li></ul>
        <button className="store-button" type="button" disabled={Boolean(busy)} onClick={() => pay(1)}>{busy ? "Opening secure payment…" : `Pay ${formatMoney(order.balanceToPay)}`}</button></>}
      {order.action === "designBook" && <button className="store-button" type="button" disabled={Boolean(busy)} onClick={openBook}>{busy ? "Opening the editor…" : "Open the Travel Book editor"}</button>}
      {order.action === "reviewProof" && (order.signedIn ? <a className="store-button" href="#proofs">Go to your proof</a> : <SignInToReview order={order} canSignIn={canSignIn} />)}
      {order.action === "sendContent" && <Content order={order} onChange={onChange} />}
    </section>

    {early && <section className="account-card" id="photos"><div><h2>Add and edit your photos</h2>
      <p className="account-muted">You can do this now, before you pay. Everything is saved with your order. We start work, and you can download edited photos, once the deposit is paid.</p></div>
      <Content order={order} onChange={onChange} /></section>}

    {order.signedIn && reviewItems.length > 0 && <div id="proofs">{reviewItems.map((item) => <Proofs key={item.id} item={item} canDecide={designing} onChange={onChange} />)}</div>}

    {order.hasTravelBook && order.depositPaid && order.action !== "designBook" && open && <section className="account-card"><h2>Your Travel Book</h2>
      <p className="account-muted">{order.travelBookSubmitted ? "You sent your book for print. You can still open it and download the digital PDF." : "Lay out your pages and send the book for print when it is ready."}</p>
      <button className="account-button" type="button" disabled={Boolean(busy)} onClick={openBook}>{busy === "book" ? "Opening…" : "Open the Travel Book editor"}</button></section>}

    {order.depositPaid && open && order.action !== "sendContent" && (order.needsContent || order.hasTravelBook) &&
      <section className="account-card"><details><summary>{order.needsContent ? "Your photos and text" : "Photos for your book"}</summary><Content order={order} onChange={onChange} /></details></section>}

    {!order.signedIn && !canSignIn && order.depositPaid && open && order.action !== "reviewProof" && <section className="account-card"><h2>Set a password</h2>
      <p className="account-muted">{order.needsContent ? "You will need one to approve your proofs. It also shows all your orders in one place." : "Then you can see all your orders in one place."}</p><SetPassword order={order} /></section>}

    <section className="account-card"><h2>Order details</h2>
      <ul className="account-lines">{order.items.map((item) => <li key={item.id}><span>{item.productName}{item.options?.[0]?.name ? `, ${item.options[0].name}` : ""} × {item.quantity}{item.designKind === "Copy" ? ", copy of the event’s keepsake" : ""}</span><strong>{formatMoney(item.lineTotal)}</strong></li>)}
        {order.discountAmount > 0 && <li><span>Event discount</span><strong>−{formatMoney(order.discountAmount)}</strong></li>}
        <li><span>Delivery</span><strong>{order.deliveryCost == null ? "Added to the balance" : formatMoney(order.deliveryCost)}</strong></li>
        <li><span>Order total{order.deliveryCost == null ? ", without delivery" : ""}</span><strong>{formatMoney(order.totalAmount + (order.deliveryCost || 0))}</strong></li>
        {paid.map((payment) => <li key={payment.reference}><span>{payment.purpose} paid {formatDate(payment.createdAt)} <a href={receiptHref(payment)}>Receipt</a></span><strong>{formatMoney(payment.amount, payment.currency)}</strong></li>)}</ul>
      <ul className="account-lines account-details"><li><span>Delivery address</span><strong>{[order.deliveryAddress, order.deliveryCity, order.deliveryState, order.deliveryPostalCode, order.deliveryCountry].filter(Boolean).join(", ")}</strong></li>
        {order.eventDate && <li><span>Event date</span><strong>{formatDate(order.eventDate)}</strong></li>}<li><span>Ordered</span><strong>{formatDate(order.createdAt)}</strong></li></ul></section>
  </main>;
}

function Progress({ steps }) {
  const current = steps.findIndex((step) => step.state === "current");
  return <div className="order-progress">
    <p className="order-progress-short">{current < 0 ? "All steps done" : `Step ${current + 1} of ${steps.length}: ${steps[current].label}`}</p>
    <ol>{steps.map((step) => <li key={step.label} className={step.state} aria-current={step.state === "current" ? "step" : undefined}><i aria-hidden="true">{step.state === "done" ? "✓" : ""}</i><span>{step.label}</span></li>)}</ol></div>;
}

function SignInToReview({ order, canSignIn }) {
  const session = getSession();
  return <div className="order-sign-in">
    <p className="account-muted">Approving a proof needs your own sign-in, so nobody else can do it for you.{session ? ` You are signed in as ${session.email}, which is not the account of this order.` : ""}</p>
    {canSignIn ? <a className="store-button" href={`/login?next=${encodeURIComponent(`/order/${order.id}`)}`}>Sign in to review your proof</a> : <SetPassword order={order} primary />}
  </div>;
}

function SetPassword({ order, primary = false }) {
  const [state, setState] = useState({ busy: false, error: "", done: "" });
  const send = async () => {
    setState({ busy: true, error: "", done: "" });
    try {
      const result = await apiRequest(`/api/v1/orders/${order.id}/account`, { method: "POST" });
      if (result.canSignIn) { window.location.assign(`/login?next=${encodeURIComponent(`/order/${order.id}`)}`); return; }
      setState({ busy: false, error: "", done: `We sent a link to ${result.email}. Open it to set your password. It brings you straight back to this order.` });
    } catch (requestError) { setState({ busy: false, error: requestError.message, done: "" }); }
  };
  if (state.done) return <p className="auth-success" role="status">{state.done}</p>;
  return <>{state.error && <div className="store-alert" role="alert">{state.error}</div>}
    <button className={primary ? "store-button" : "account-button"} type="button" disabled={state.busy} onClick={send}>{state.busy ? "Sending…" : "Email me a link to set a password"}</button></>;
}

/** Everything we need from the customer: photos, the photographer, the text, and the word that it is all there. */
function Content({ order, onChange }) {
  const [events, setEvents] = useState([]);
  const [text, setText] = useState(order.contentText || "");
  const [state, setState] = useState({ error: "", notice: "", busy: false });
  const waiting = order.status === "WaitingForContent";
  const unsaved = text.trim() !== (order.contentText || "");
  useEffect(() => { if (order.signedIn && !order.eventFixed) apiRequest("/api/v1/events").then(setEvents).catch(() => {}); }, [order.signedIn, order.eventFixed]);
  const run = async (work, notice) => {
    setState({ error: "", notice: "", busy: true });
    try {
      await work();
      await onChange();
      setState({ error: "", notice, busy: false });
    } catch (requestError) { setState({ error: requestError.message, notice: "", busy: false }); }
  };
  const save = (path, body) => apiRequest(`/api/v1/orders/${order.id}/${path}`, { method: "PUT", body: JSON.stringify(body) });
  const finish = () => window.confirm("Have you added all your photos and text? We start designing with what is here.") && run(async () => {
    if (unsaved) await save("content", { text });
    await apiRequest(`/api/v1/orders/${order.id}/content-sent`, { method: "POST" });
    window.scrollTo({ top: 0 });
  }, "");
  return <div className="content-intake">
    <h3>Photos</h3>
    {events.length > 0 && <label>Use the photo library of this event<select value={order.eventId || ""} disabled={state.busy} onChange={(event) => run(() => save("event", { eventId: event.target.value || null }), event.target.value ? "Your designer can now use this event’s photos." : "The event’s photos are no longer shared with this order.")}>
      <option value="">No event</option>{events.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>}
    <PhotoLibrary key={order.eventId || "none"} scope="orders" id={order.id} paid={order.depositPaid} />
    {!order.signedIn && order.eventId && <p className="account-muted">Your event’s photo library is used as well. Sign in to see it.</p>}
    {order.needsContent && <form onSubmit={(event) => { event.preventDefault(); run(() => save("content", { text }), "Your text is saved."); }}>
      <h3>Text</h3>
      <label>Your story, names as they should be printed, order of events, messages and thanks<textarea rows="7" maxLength="20000" value={text} onChange={(event) => setText(event.target.value)} /></label>
      <button className="account-button" disabled={state.busy || !unsaved}>{unsaved || !text ? "Save text" : "Text saved"}</button></form>}
    {state.error && <div className="store-alert" role="alert">{state.error}</div>}{state.notice && <p className="auth-success" role="status">{state.notice}</p>}
    {waiting && <div className="content-done"><div><h3>All done?</h3><p className="account-muted">Tell us when everything is here, and we start your design.</p></div>
      <button className="store-button" type="button" disabled={state.busy} onClick={finish}>I’ve sent everything</button></div>}
  </div>;
}

function Proofs({ item, canDecide, onChange }) {
  const [latest, ...earlier] = item.proofs;
  const [comment, setComment] = useState("");
  const [checked, setChecked] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [open, setOpen] = useState(latest.status !== "Approved");
  const decide = async (approved) => {
    if (approved && !window.confirm(`Approve this proof of your ${item.productName}? It will be printed exactly as shown.`)) return;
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
  return <section className="account-card">
    <div className="account-card-head"><div><h2>{item.productName}</h2><p className="account-muted">Proof {latest.revisionNumber}, sent {formatDate(latest.createdAt)}</p></div><span className="account-chip">{PROOF_STATUS[latest.status]}</span></div>
    {latest.designerNote && <p className="account-note"><strong>Note from your designer</strong>{latest.designerNote}</p>}
    {latest.status === "Approved" ? <details open={open} onToggle={(event) => setOpen(event.currentTarget.open)}><summary>See the approved design</summary>{open && <ProofFile proof={latest} />}</details> : <ProofFile proof={latest} />}
    {latest.status === "Uploaded" && canDecide ? <div className="proof-decision">
      <label>What should we change?<textarea rows="4" maxLength="2000" value={comment} onChange={(event) => setComment(event.target.value)} placeholder="List every change in one go, with page numbers." /></label>
      <label className="account-check"><input type="checkbox" checked={checked} onChange={(event) => setChecked(event.target.checked)} /> I have checked all names, spellings, dates and photos.</label>
      {error && <div className="store-alert" role="alert">{error}</div>}
      <div className="account-actions"><button className="store-button" type="button" disabled={busy || !checked} onClick={() => decide(true)}>Approve this proof</button><button className="account-button" type="button" disabled={busy || !comment.trim()} onClick={() => decide(false)}>Ask for changes</button></div>
    </div> : latest.generalComment && <p className="account-note"><strong>{latest.status === "Approved" ? "Your comment" : "Changes you asked for"}{latest.decidedAt ? `, ${formatDate(latest.decidedAt)}` : ""}</strong>{latest.generalComment}</p>}
    {earlier.length > 0 && <details><summary>Earlier proofs ({earlier.length})</summary>{earlier.map((proof) => <p className="account-note" key={proof.id}><strong>Proof {proof.revisionNumber}, {PROOF_STATUS[proof.status].toLowerCase()}</strong>{proof.generalComment}</p>)}</details>}
  </section>;
}
