import { useEffect, useState } from "react";
import ProofFile from "./ProofFile.jsx";
import { PageTitle, StatusBadge, date, money } from "./AdminShared.jsx";

const STATUSES = [
  ["WaitingForDeposit", "Waiting for deposit"], ["WaitingForContent", "Waiting for photos and text"], ["InDesign", "In design"],
  ["ProofReview", "Proof to review"], ["BalanceDue", "Balance due"], ["ReadyToPrint", "Ready to print"], ["Printing", "Printing"],
  ["Sent", "Sent"], ["Completed", "Completed"], ["Cancelled", "Cancelled"],
];
const PROOF_STATUS = { Uploaded: "waiting for the customer", Approved: "approved", RevisionRequested: "changes requested" };
const productNames = (order) => order.items.map((item) => `${item.productName} × ${item.quantity}`).join(", ");

const LISTS = [
  ["needsDesigner", "Choose a designer", "The photos and text are in, and nobody is on the job yet."],
  ["balanceToRequest", "Add the delivery cost and request the balance", "Every design in these orders is final."],
  ["readyToPrint", "Ready to print", "Paid in full. Send the files to the printer, then mark the order as printing."],
  ["toSend", "At the printer", "Mark an order as sent when it leaves for the customer."],
  ["sent", "On the way", "Mark an order as completed when it has arrived."],
];

/** What the team has to do now, one button per order. */
export function WorkLists({ work, designers, api, onOrder, onChanged }) {
  const lists = LISTS.filter(([key]) => work[key].length);
  const waiting = [["the deposit", work.waiting.deposit], ["photos and text", work.waiting.content], ["the designer or Travel Book", work.waiting.design], ["proof approval", work.waiting.proof], ["the balance", work.waiting.balance]].filter(([, count]) => count);
  return <div className="work-lists">
    {lists.map(([key, title, note]) => <section className="admin-panel work-list" key={key}><h2>{title} <span>({work[key].length})</span></h2><p className="work-list-note">{note}</p>
      {work[key].map((order) => <div className="work-row" key={order.id}><div><button type="button" className="work-open" onClick={() => onOrder(order)}>{order.orderNumber}</button><p>{order.customerName}{order.eventName ? `, ${order.eventName}` : ""}{order.eventDate ? `, event on ${date(order.eventDate)}` : ""}</p><p>{productNames(order)}</p></div>
        <NextStep order={order} designers={designers} api={api} onChanged={onChanged} /></div>)}</section>)}
    {work.enquiries.length > 0 && <section className="admin-panel work-list"><h2>Questions and quote requests <span>({work.enquiries.length})</span></h2><p className="work-list-note">Answer from your own mailbox, then mark it as answered.</p>
      {work.enquiries.map((item) => <Enquiry key={item.id} item={item} api={api} onChanged={onChanged} />)}</section>}
    {!lists.length && !work.enquiries.length && <section className="admin-panel admin-empty"><strong>All caught up</strong><p>Orders appear here when they need you.</p></section>}
    {waiting.length > 0 && <section className="admin-panel work-waiting"><h2>Waiting for others</h2>{waiting.map(([label, count]) => <span key={label}><strong>{count}</strong> for {label}</span>)}</section>}
  </div>;
}

function Enquiry({ item, api, onChanged }) {
  const [busy, setBusy] = useState(false);
  const subject = encodeURIComponent(item.kind === "Quote" ? `Your quote for ${item.productName}` : "Your question to DearMemory");
  const answered = async () => {
    setBusy(true);
    try { await api(`/api/v1/admin/enquiries/${item.id}/answered`, { method: "POST" }); await onChanged(item, "Marked as answered."); }
    catch (requestError) { await onChanged(item, requestError.message); setBusy(false); }
  };
  return <div className="work-row"><div><strong>{item.kind === "Quote" ? `Quote: ${item.quantity} × ${item.productName}` : "Question"}</strong><p>{item.name}, {item.email}{item.phone ? `, ${item.phone}` : ""}, {date(item.createdAt)}</p>{item.message && <p className="enquiry-text">{item.message}</p>}</div>
    <div className="work-actions"><a className="row-action" href={`mailto:${encodeURIComponent(item.email)}?subject=${subject}`}>Write email</a><button className="admin-primary-button compact" type="button" disabled={busy} onClick={answered}>Mark as answered</button></div></div>;
}

/** The one thing the team does next for an order, and the email it sends. */
function NextStep({ order, designers, api, onChanged }) {
  const step = order.next;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const submit = async (event) => {
    event.preventDefault();
    const values = Object.fromEntries(new FormData(event.currentTarget));
    if (step.note && !window.confirm(`${step.label}? ${step.note}`)) return;
    setBusy(true);
    setError("");
    try {
      let message = `${order.orderNumber}: done.`;
      if (step.action === "designer") {
        await api(`/api/v1/orders/${order.id}/designer`, { method: "PUT", body: JSON.stringify({ designerId: values.designerId }) });
        message = `${order.orderNumber}: the designer has the job and gets an email.`;
      } else if (step.action === "balance") {
        await api(`/api/v1/orders/${order.id}/balance`, { method: "POST", body: JSON.stringify({ deliveryCost: Number(values.deliveryCost) }) });
        message = `${order.orderNumber}: the customer gets an email with the balance to pay.`;
      } else {
        const result = await api(`/api/v1/orders/${order.id}/status`, { method: "POST", body: JSON.stringify({ status: step.to }) });
        message = `${order.orderNumber}: ${result.order.statusName.toLowerCase()}.${result.emailQueued ? " The customer gets an email." : ""}`;
      }
      await onChanged(order, message);
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  if (!step) return null;
  return <form className="next-step" onSubmit={submit}>
    {step.action === "designer" && <label>Designer<select name="designerId" required defaultValue=""><option value="">Choose</option>{designers.map((item) => <option key={item.id} value={item.id}>{item.fullName || item.email}</option>)}</select></label>}
    {step.action === "balance" && <label>Delivery cost (₦)<input name="deliveryCost" type="number" min="0" step="0.01" required /></label>}
    <button className="admin-primary-button compact" disabled={busy}>{busy ? "Saving…" : step.action === "designer" ? "Give the job" : step.label}</button>
    <small>{step.action === "designer" && !designers.length ? "Nobody has the Designer role yet. Add one under Users." : step.email || step.note}</small>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
  </form>;
}

export function OrdersView({ data, search, setSearch, statusFilter, setStatusFilter, onOrder }) {
  return <>
    <PageTitle eyebrow="ORDER DESK" title="Orders" description="Every order and the step it is on. Orders move by themselves when a customer pays, sends photos or approves." />
    <div className="admin-toolbar"><SearchField value={search} onChange={setSearch} /><select className="admin-filter" aria-label="Filter by step" value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}><option value="">All steps</option>{STATUSES.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select><span className="results-count">{data?.length ?? 0} orders</span></div>
    <section className="admin-panel table-panel"><OrderTable orders={data} onOrder={onOrder} /></section>
  </>;
}

function SearchField({ value, onChange }) {
  return <label className="admin-search"><span>⌕</span><input value={value} onChange={(event) => onChange(event.target.value)} placeholder="Search order number or customer…" /></label>;
}

function OrderTable({ orders, onOrder }) {
  if (!orders) return null;
  if (!orders.length) return <div className="admin-empty"><span>▤</span><strong>No orders to show</strong><p>Orders appear here as soon as customers place them.</p></div>;
  return <div className="admin-table-wrap"><table className="admin-table"><thead><tr><th>ORDER</th><th>CUSTOMER</th><th>DATE</th><th>AMOUNT</th><th>STEP</th><th>NEXT FOR YOU</th></tr></thead><tbody>
    {orders.map((order) => <tr key={order.id} onClick={() => onOrder(order)} className="clickable-row">
      <td><button type="button" className="work-open order-number">{order.orderNumber}</button><small>{productNames(order)}</small></td>
      <td><strong>{order.customerName || "Customer"}</strong><small>{order.customerEmail}</small></td>
      <td>{date(order.createdAt)}</td><td className="table-money">{money(order.totalAmount + (order.deliveryCost || 0))}</td>
      <td><StatusBadge value={order.status} label={order.statusName} /></td>
      <td>{order.next && !order.next.note ? order.next.label : ""}</td>
    </tr>)}
  </tbody></table></div>;
}

export function OrderModal({ order, api, onChanged, onCreateEvent, onClose }) {
  const [designers, setDesigners] = useState([]);
  const [error, setError] = useState("");
  useEffect(() => { api("/api/v1/admin/designers").then(setDesigners).catch((requestError) => setError(requestError.message)); }, [api]);
  const started = !["WaitingForDeposit", "Cancelled"].includes(order.status);
  return <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}><section className="admin-modal order-detail-modal" role="dialog" aria-label={`Order ${order.orderNumber}`}>
    <div className="modal-head"><div><p>ORDER DETAIL</p><h2>{order.orderNumber}</h2></div><button type="button" className="modal-close" aria-label="Close" onClick={onClose}>×</button></div>
    <div className="order-detail-meta"><div><span>Customer</span><strong>{order.customerName || order.customerId}</strong><small>{[order.customerEmail, order.customerPhone].filter(Boolean).join(", ")}</small></div><div><span>Placed</span><strong>{date(order.createdAt)}</strong></div><div><span>Event</span><strong>{order.eventName || "None"}</strong><small>{order.eventDate ? date(order.eventDate) : ""}</small></div></div>
    <div className="order-next-step"><StatusBadge value={order.status} label={order.statusName} />
      {order.next ? <><NextStep key={order.status} order={order} designers={designers} api={api} onChanged={onChanged} /></> : <p>{WAITING[order.status] || "Nothing to do for you."}</p>}</div>
    {error && <div className="admin-alert error" role="alert">{error}</div>}
    {started && <Products order={order} designers={designers} api={api} onChanged={onChanged} />}
    <h3 className="detail-subhead">Amounts</h3>
    <div className="detail-items">{order.items.map((item) => <div key={item.id}><span>{item.productName} <small>× {item.quantity}</small></span><strong>{money(item.lineTotal)}</strong></div>)}</div>
    <div className="order-totals">{order.discountAmount > 0 && <div><span>Discount</span><strong>−{money(order.discountAmount)}</strong></div>}<div><span>50% deposit</span><strong>{money(order.depositAmount)}</strong></div><div><span>Balance</span><strong>{money(order.balanceAmount)}</strong></div>
      <div><span>Delivery</span><strong>{order.deliveryCost == null ? "Not set" : money(order.deliveryCost)}</strong></div><div><span>Order total</span><strong>{money(order.totalAmount + (order.deliveryCost || 0))}</strong></div></div>
    {order.status === "BalanceDue" && order.deliveryCost != null && <ChangeDelivery order={order} api={api} onChanged={onChanged} />}
    <h3 className="detail-subhead">Payments</h3>
    {order.payments.length ? <div className="detail-items">{order.payments.map((payment) => <div key={payment.id}><span>{payment.purpose}, {payment.status.toLowerCase()} <small>{payment.reference}, {date(payment.createdAt)}</small></span><strong>{money(payment.amount)}</strong></div>)}</div> : <p className="modal-intro">No payments yet.</p>}
    <h3 className="detail-subhead">Delivery address</h3><p className="modal-intro">{[order.deliveryAddress, order.deliveryCity, order.deliveryState, order.deliveryPostalCode, order.deliveryCountry].filter(Boolean).join(", ")}</p>
    <h3 className="detail-subhead">Event page</h3>
    {order.eventId ? <p className="modal-intro">This order is linked to an event. Its guest page is under Events.</p>
      : started && !order.items.some((item) => item.designKind === "Copy") ? <p className="modal-intro"><button type="button" className="row-action" onClick={() => onCreateEvent(order)}>Create event page</button> The customer becomes the owner.</p>
        : <p className="modal-intro">No event page.</p>}
    <Corrections order={order} api={api} onChanged={onChanged} />
    <div className="modal-actions"><button className="admin-primary-button" type="button" onClick={onClose}>Done</button></div>
  </section></div>;
}

const WAITING = {
  WaitingForDeposit: "Waiting for the customer to pay the deposit.",
  InDesign: "In the hands of the designer, or of the customer for a Travel Book.",
  ProofReview: "Waiting for the customer to review the proof.",
  BalanceDue: "Waiting for the customer to pay the balance.",
};

function Products({ order, designers, api, onChanged }) {
  const [message, setMessage] = useState("");
  const designing = ["WaitingForContent", "InDesign", "ProofReview"].includes(order.status);
  const assign = async (id) => {
    setMessage("");
    try {
      await api(`/api/v1/orders/${order.id}/designer`, { method: "PUT", body: JSON.stringify({ designerId: id || null }) });
      await onChanged(order, id ? "Designer changed and emailed." : "Designer removed.");
    } catch (requestError) { setMessage(requestError.message); }
  };
  return <div className="order-design"><h3 className="detail-subhead">Design</h3>
    {order.needsDesigner && <><label>Designer<select disabled={!designing} value={order.designerId || ""} onChange={(event) => assign(event.target.value)}><option value="">Not assigned</option>{designers.map((designer) => <option key={designer.id} value={designer.id}>{designer.fullName || designer.email}</option>)}</select></label>
      <p>{order.contentSentAt ? `The customer sent their photos and text on ${date(order.contentSentAt)}.` : "The customer has not said yet that all photos and text are in."} <a href={`/photo-studio/${order.id}`} target="_blank" rel="noreferrer">Open the customer’s photos ↗</a></p></>}
    {message && <div className="admin-alert error" role="alert">{message}</div>}
    {order.items.map((item) => <Product key={item.id} order={order} item={item} designing={designing} api={api} onChanged={onChanged} />)}
  </div>;
}

const FINDING_LABEL = { Error: "Fix", Warning: "Check", Info: "Note" };

function PrintCheck({ report }) {
  return <div className={`admin-alert ${report.passed ? "" : "error"}`} role="status">
    <strong>{report.passed ? "No problems found. The approved proof can go to the printer." : "Fix these before it goes to the printer."}</strong>
    <ul>{report.findings.map((finding, index) => <li key={index}><strong>{FINDING_LABEL[finding.level]}:</strong> {finding.message}</li>)}</ul>
  </div>;
}

function Product({ order, item, designing, api, onChanged }) {
  const [viewing, setViewing] = useState(null);
  const [printCheck, setPrintCheck] = useState(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const latest = item.proofs[0];
  const run = async (work) => {
    setBusy(true);
    setError("");
    try { await work(); } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  const checkPrintFile = () => run(async () => setPrintCheck(await api(`/api/v1/proofs/${latest.id}/print-file`, { method: "POST" })));
  const upload = (event) => {
    event.preventDefault();
    const form = event.currentTarget;
    const body = new FormData(form);
    body.append("itemId", item.id);
    run(async () => {
      await api(`/api/v1/proofs/orders/${order.id}`, { method: "POST", body });
      form.reset();
      await onChanged(order, "Proof saved. The customer gets an email.");
    });
  };
  const downloadBook = async (id) => {
    const book = await api(`/api/v1/admin/travel-books/${id}/print-file`);
    const { downloadTravelBookPdf } = await import("./travel-book-export.js");
    await downloadTravelBookPdf(book);
  };
  const openOriginal = () => run(async () => {
    const design = await api(`/api/v1/admin/order-items/${item.sourceItemId}/design`);
    if (design.travelBookId) await downloadBook(design.travelBookId);
    else if (design.proof) setViewing(design.proof);
    else setError(`The design in order ${design.orderNumber} is being changed. Wait until it is approved again.`);
  });
  const name = <strong>{item.productName} × {item.quantity}</strong>;
  if (item.designKind === "Copy") return <div className="order-product"><p>{name}: a copy of the host’s approved design.</p>
    <button type="button" className="row-action" disabled={busy} onClick={viewing ? () => setViewing(null) : openOriginal}>{viewing ? "Hide design" : "Open the approved design"}</button>{viewing && <ProofFile proof={viewing} />}
    {error && <div className="admin-alert error" role="alert">{error}</div>}</div>;
  if (item.designKind === "Customer") return <div className="order-product"><p>{name}: {item.designed ? `sent for print by the customer on ${date(order.travelBook?.submittedAt)}.` : "the customer is designing it."}</p>
    {item.designed && <button type="button" className="row-action" disabled={busy} onClick={() => run(() => downloadBook(order.travelBook.id))}>{busy ? "Preparing PDF…" : "Download print PDF"}</button>}
    {error && <div className="admin-alert error" role="alert">{error}</div>}</div>;
  return <div className="order-product"><p>{name}: {latest ? `proof ${latest.revisionNumber}, ${PROOF_STATUS[latest.status]}` : "no proof yet"}.{latest?.generalComment ? `\nCustomer: ${latest.generalComment}` : ""}</p>
    {latest && <button type="button" className="row-action" onClick={() => setViewing(viewing ? null : latest)}>{viewing ? "Hide proof" : "View proof"}</button>}{viewing && <ProofFile proof={viewing} />}
    {latest?.status === "Approved" && <button type="button" className="row-action" disabled={busy} onClick={checkPrintFile}>{busy ? "Checking…" : "Check print file"}</button>}
    {printCheck && printCheck.proofId === latest?.id && <PrintCheck report={printCheck} />}
    {designing && latest?.status !== "Approved" && <details><summary>Upload a proof yourself</summary><form onSubmit={upload}><label>PDF or image<input name="uploadFile" type="file" required accept="application/pdf,image/jpeg,image/png,image/webp" /></label><label>Note to the customer<textarea name="note" rows="2" maxLength="2000" /></label><button className="admin-secondary-button" disabled={busy}>Upload and email the customer</button></form></details>}
    {error && <div className="admin-alert error" role="alert">{error}</div>}</div>;
}

function ChangeDelivery({ order, api, onChanged }) {
  const [error, setError] = useState("");
  const submit = async (event) => {
    event.preventDefault();
    const deliveryCost = Number(new FormData(event.currentTarget).get("deliveryCost"));
    setError("");
    try {
      await api(`/api/v1/orders/${order.id}/balance`, { method: "POST", body: JSON.stringify({ deliveryCost }) });
      await onChanged(order, "Delivery cost changed. The customer gets a new email with the balance.");
    } catch (requestError) { setError(requestError.message); }
  };
  return <details><summary>Change the delivery cost</summary><form className="next-step" onSubmit={submit}><label>Delivery cost (₦)<input name="deliveryCost" type="number" min="0" step="0.01" required defaultValue={order.deliveryCost} /></label><button className="admin-secondary-button">Save and email the customer</button></form>
    {error && <div className="admin-alert error" role="alert">{error}</div>}</details>;
}

/** For mistakes: one step back, a design that was approved too early, a cancelled order. */
function Corrections({ order, api, onChanged }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const run = async (question, work, message) => {
    if (!window.confirm(question)) return;
    setBusy(true);
    setError("");
    try { await work(); await onChanged(order, message); }
    catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };
  const move = (status) => api(`/api/v1/orders/${order.id}/status`, { method: "POST", body: JSON.stringify({ status, confirm: true }) });
  const back = { Printing: ["ReadyToPrint", "Ready to print"], Sent: ["Printing", "Printing"], Completed: ["Sent", "Sent"] }[order.status];
  const beforePrint = ["InDesign", "ProofReview", "BalanceDue", "ReadyToPrint"].includes(order.status);
  const approved = beforePrint ? order.items.filter((item) => item.proofs[0]?.status === "Approved") : [];
  const reopen = (item) => {
    const reason = window.prompt(`Why does the ${item.productName} need changes? The designer and the customer see this.`);
    if (reason?.trim()) run(`Reopen the approved proof of the ${item.productName}?`, () => api(`/api/v1/proofs/${item.proofs[0].id}/reopen`, { method: "POST", body: JSON.stringify({ reason: reason.trim() }) }), "The proof is open for changes again.");
  };
  const actions = [
    back && <button key="back" type="button" className="row-action" disabled={busy} onClick={() => run(`Move this order back to “${back[1]}”?`, () => move(back[0]), `The order is back on “${back[1]}”.`)}>Back to “{back[1]}”</button>,
    ...approved.map((item) => <button key={item.id} type="button" className="row-action" disabled={busy} onClick={() => reopen(item)}>Reopen the {item.productName} design</button>),
    beforePrint && order.travelBook?.status === "SubmittedForPrint" && <button key="book" type="button" className="row-action" disabled={busy} onClick={() => run("Let the customer change their Travel Book again? They get an email.", () => api(`/api/v1/admin/travel-books/${order.travelBook.id}/reopen`, { method: "POST" }), "The customer can change the book again and gets an email.")}>Reopen the Travel Book</button>,
    order.status === "Cancelled" && <button key="restore" type="button" className="row-action" disabled={busy} onClick={() => run("Restore this order? It goes back to the step it belongs in. No email is sent, so tell the customer yourself.", () => move("WaitingForDeposit"), "The order is restored.")}>Restore this order</button>,
    !["Sent", "Completed", "Cancelled"].includes(order.status) && <button key="cancel" type="button" className="row-action danger" disabled={busy} onClick={() => run(`Cancel this order? The customer gets an email.${order.depositPaid ? " Money already paid is not returned automatically." : ""}`, () => move("Cancelled"), "The order is cancelled and the customer gets an email.")}>Cancel this order</button>,
  ].filter(Boolean);
  if (!actions.length) return null;
  return <details className="order-corrections"><summary>Correct a mistake</summary><div>{actions}</div>{error && <div className="admin-alert error" role="alert">{error}</div>}</details>;
}
