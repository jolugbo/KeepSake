import { useEffect, useState } from "react";
import { Shell } from "./Storefront.jsx";
import { apiRequest, getSession } from "./session.js";
import "./account.css";

const ANSWERS = [
  ["What happens after I order?", "You pay a 50% deposit, then send us your photos and text on your order page. A designer makes your keepsake and sends you a proof. When you approve it, we add the delivery cost, you pay the balance, and we print and send it."],
  ["Where do I send my photos and text?", "On your order page. Open the link in any of our emails about your order. You do not need an account for this. You can also upload a Word document (.docx) with your photos and what you want changed on each one."],
  ["Can I edit my photos before I pay?", "Yes. At checkout, choose to add and edit your photos first. You can download the edited photos once the deposit is paid."],
  ["I lost the link to my order.", <>Use <a href="/track">Find my order</a> with your order number and email address. We email you a new link.</>],
  ["Why do I need a password to approve a proof?", "What you approve is what we print, so we make sure it is really you. Your order page sends you a link to set a password."],
  ["When do I pay for delivery?", "Together with the balance. We work out the cost for your address after you approve the design, and show it before you pay."],
  ["How do I order a copy from an event?", "Open the event’s guest page with the QR code or link from the host. Copies open once the host has approved the design."],
  ["I need more copies than the shop allows.", <><a href="/quote">Request a quote</a> and tell us the product and quantity.</>],
];

/** Help and quote requests share one page: /help has answers and a question form, /quote the quote form. */
export default function HelpPage() {
  const quote = window.location.pathname.startsWith("/quote");
  return <Shell><main className="store-content account-page">
    <div className="account-head"><div><p className="store-kicker">{quote ? "LARGER ORDERS" : "HERE FOR YOU"}</p><h1>{quote ? "Request a quote." : "How can we help?"}</h1></div><div>{quote ? <a href="/help">Help</a> : <a href="/quote">Request a quote</a>}</div></div>
    {!quote && <section className="account-card">{ANSWERS.map(([question, answer]) => <details key={question}><summary>{question}</summary><p className="account-muted">{answer}</p></details>)}</section>}
    <EnquiryForm quote={quote} />
  </main></Shell>;
}

function EnquiryForm({ quote }) {
  const session = getSession();
  const [products, setProducts] = useState([]);
  const [product, setProduct] = useState(() => new URLSearchParams(window.location.search).get("product") || "");
  const [state, setState] = useState({ busy: false, error: "", done: "" });
  useEffect(() => { if (quote) apiRequest("/api/v1/products").then(setProducts).catch(() => {}); }, [quote]);
  const submit = async (event) => {
    event.preventDefault();
    const { quantity, ...values } = Object.fromEntries(new FormData(event.currentTarget));
    setState({ busy: true, error: "", done: "" });
    try {
      const result = await apiRequest("/api/v1/public/enquiries", { method: "POST", body: JSON.stringify({ ...values, kind: quote ? "Quote" : "Question", quantity: quantity ? Number(quantity) : null }) });
      setState({ busy: false, error: "", done: result.message });
    } catch (requestError) { setState({ busy: false, error: requestError.message, done: "" }); }
  };
  if (state.done) return <section className="account-card"><p className="auth-success" role="status">{state.done}</p></section>;
  return <section className="account-card account-profile"><h2>{quote ? "Tell us what you need" : "Ask us a question"}</h2>
    <p className="account-muted">{quote ? "For larger quantities, and for keepsakes without a fixed price. We answer by email." : "We answer by email. Add your order number if it is about an order."}</p>
    <form onSubmit={submit}>
      {state.error && <div className="store-alert" role="alert">{state.error}</div>}
      <label>Your name<input name="name" required maxLength="200" autoComplete="name" defaultValue={session?.fullName || ""} /></label>
      <label>Email address<input name="email" type="email" required maxLength="254" autoComplete="email" defaultValue={session?.email || ""} /></label>
      <label>Phone number (optional)<input name="phone" type="tel" maxLength="40" autoComplete="tel" /></label>
      {quote && <><label>Keepsake<select name="productName" required value={product} onChange={(event) => setProduct(event.target.value)}><option value="">Choose a keepsake</option>
        {products.map((item) => <option key={item.id}>{item.name}</option>)}{product && !products.some((item) => item.name === product) && <option>{product}</option>}</select></label>
      <label>How many copies?<input name="quantity" type="number" min="1" max="1000000" required /></label></>}
      <label>{quote ? "Anything else we should know? (optional)" : "Your question"}<textarea name="message" rows="5" maxLength="2000" required={!quote} /></label>
      <button className="store-button" disabled={state.busy}>{state.busy ? "Sending…" : quote ? "Send request" : "Send question"}</button>
    </form></section>;
}
