import { useEffect, useState } from "react";
import "./storefront.css";

const API_BASE = (import.meta.env.VITE_API_BASE_URL || "https://localhost:7034").replace(/\/$/, "");
const CART_KEY = "keepsake-shopping-cart";
const productImages = [
  "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=1200&q=85",
  "https://images.unsplash.com/photo-1464366400600-7168b8af9bc3?auto=format&fit=crop&w=1200&q=85",
  "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=1200&q=85",
  "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=1200&q=85",
];
const money = (value, currency = "NGN") => new Intl.NumberFormat("en-NG", {
  style: "currency", currency, maximumFractionDigits: 2,
}).format(Number(value) || 0);

async function api(path, options = {}) {
  const response = await fetch(`${API_BASE}${path}`, {
    ...options,
    headers: {
      ...(options.body ? { "Content-Type": "application/json" } : {}),
      ...options.headers,
    },
  });
  const text = await response.text();
  let result;
  try { result = text ? JSON.parse(text) : null; } catch { result = text; }
  if (!response.ok) {
    const message = typeof result === "string" ? result : result?.title || result?.message || result?.detail || `Request failed (${response.status})`;
    throw new Error(message);
  }
  return result;
}

function readCart() {
  try {
    const value = JSON.parse(localStorage.getItem(CART_KEY) || "[]");
    return Array.isArray(value) ? value : [];
  } catch {
    return [];
  }
}

function Header({ count }) {
  return <header className="store-header"><a href="/" className="store-brand">keepsake<span>.</span></a><nav><a href="/shop">Keepsakes</a><a href="/track">Track an order</a><a href="/admin">Admin</a></nav><a className="store-cart-link" href="/cart">Basket <span>{count}</span></a></header>;
}

function Shell({ children, count = 0 }) {
  return <div className="store-shell"><Header count={count} />{children}<footer className="store-footer"><a href="/">keepsake.</a><span>For all the days you want to keep.</span><a href="/shop">Explore keepsakes ↗</a></footer></div>;
}

function Storefront() {
  const [products, setProducts] = useState([]);
  const [cart, setCart] = useState(readCart);
  const [error, setError] = useState("");

  useEffect(() => {
    api("/api/v1/products")
      .then((items) => setProducts(Array.isArray(items) ? items : []))
      .catch((requestError) => setError(requestError.message));
  }, []);

  useEffect(() => {
    localStorage.setItem(CART_KEY, JSON.stringify(cart));
  }, [cart]);

  const count = cart.reduce((total, item) => total + item.quantity, 0);
  const path = window.location.pathname;
  const productId = path.startsWith("/product/") ? decodeURIComponent(path.slice("/product/".length)) : null;

  const addToCart = (product, quantity, selectedRuleIds) => {
    setCart((current) => {
      const key = `${product.id}:${[...selectedRuleIds].sort().join(",")}`;
      const existing = current.find((item) => item.key === key);
      if (existing) return current.map((item) => item.key === key ? { ...item, quantity: item.quantity + quantity } : item);
      return [...current, {
        key,
        product,
        quantity,
        priceRuleIds: selectedRuleIds,
      }];
    });
    window.location.href = "/cart";
  };

  if (path.startsWith("/receipt/")) return <PaymentReceiptPage count={count} />;
  if (path === "/cart") return <CartPage cart={cart} setCart={setCart} count={count} error={error} />;
  if (path === "/checkout") return <CheckoutPage cart={cart} setCart={setCart} count={count} />;
  if (path === "/track") return <TrackingPage count={count} />;
  if (path === "/payment/verify") return <PaymentResultPage count={count} />;
  if (productId) {
    const product = products.find((item) => item.id === productId);
    return product
      ? <ProductPage product={product} index={products.indexOf(product)} count={count} onAdd={addToCart} />
      : <Shell count={count}><section className="store-message"><p className="store-kicker">A LITTLE PATIENCE</p><h1>{error ? "We couldn’t load this keepsake." : "Finding your keepsake…"}</h1>{error && <p>{error}</p>}<a className="store-button" href="/shop">Browse all keepsakes</a></section></Shell>;
  }
  return <CatalogPage products={products} count={count} error={error} />;
}

function CatalogPage({ products, count, error }) {
  return <Shell count={count}>
    <section className="store-hero"><div><p className="store-kicker">MADE FOR YOUR MILESTONES</p><h1>Choose a way to <em>remember.</em></h1><p>Thoughtful keepsakes for the moments, the people and all the little details you want to hold onto.</p></div><img src={productImages[0]} alt="A couple sharing a joyful celebration" /></section>
    <section className="catalog-section"><div className="catalog-heading"><div><p className="store-kicker">THE KEEPSAKE COLLECTION</p><h2>Made to be kept.</h2></div><span>{products.length} keepsakes</span></div>
      {error && <div className="store-alert" role="alert">{error}</div>}
      {!products.length && !error && <div className="store-loading">Preparing the collection…</div>}
      <div className="catalog-grid">{products.map((product, index) => <a className="catalog-card" href={`/product/${encodeURIComponent(product.id)}`} key={product.id}>
        <div className="catalog-image"><img src={productImages[index % productImages.length]} alt={product.name} loading="lazy" /><span>0{index + 1} / KEEPSAKE</span></div>
        <div className="catalog-card-copy"><div><h3>{product.name}</h3><p>{product.description || "A considered keepsake, made just for your story."}</p></div><strong>{money(product.basePrice)} <span>↗</span></strong></div>
      </a>)}</div>
    </section>
  </Shell>;
}

function ProductPage({ product, index, count, onAdd }) {
  const [quantity, setQuantity] = useState(1);
  const [selected, setSelected] = useState([]);
  const options = (product.priceRules || []).filter((rule) => rule.isActive);
  const unitPrice = Number(product.basePrice) + options.filter((rule) => selected.includes(rule.id)).reduce((sum, rule) => sum + Number(rule.priceAdjustment), 0);
  return <Shell count={count}>
    <div className="store-breadcrumb"><a href="/shop">Keepsakes</a><span>/</span><span>{product.name}</span></div>
    <main className="product-detail">
      <div className="product-detail-image"><img src={productImages[index % productImages.length]} alt={product.name} /></div>
      <div className="product-detail-copy"><p className="store-kicker">A KEEPSAKE FOR YOUR STORY</p><h1>{product.name}</h1><p className="product-description">{product.description || "A beautifully made keepsake for the moments and people you want to remember."}</p><div className="product-price">{money(unitPrice)} <small>per keepsake</small></div>
        {options.length > 0 && <fieldset className="product-options"><legend>Make it yours</legend>{options.map((option) => <label key={option.id}><input type="checkbox" checked={selected.includes(option.id)} onChange={(event) => setSelected((value) => event.target.checked ? [...value, option.id] : value.filter((id) => id !== option.id))} /><span><strong>{option.name}</strong><small>{option.parameter || "Available option"}</small></span><b>{Number(option.priceAdjustment) >= 0 ? "+" : "−"}{money(Math.abs(Number(option.priceAdjustment)))}</b></label>)}</fieldset>}
        <label className="quantity-control">Quantity <input type="number" min="1" max="100" value={quantity} onChange={(event) => setQuantity(Math.max(1, Math.min(100, Number(event.target.value) || 1)))} /></label>
        <div className="product-detail-total"><span>Estimated total</span><strong>{money(unitPrice * quantity)}</strong></div>
        <button className="store-button" type="button" onClick={() => onAdd(product, quantity, selected)}>Add to basket <span>→</span></button>
        <p className="product-reassurance">Your price is confirmed securely at checkout. Pay a 50% deposit to begin.</p>
      </div>
    </main>
  </Shell>;
}

function CartPage({ cart, setCart, count, error }) {
  const subtotal = cart.reduce((sum, item) => {
    const rules = item.product.priceRules || [];
    const unitPrice = Number(item.product.basePrice) + rules.filter((rule) => item.priceRuleIds.includes(rule.id)).reduce((value, rule) => value + Number(rule.priceAdjustment), 0);
    return sum + unitPrice * item.quantity;
  }, 0);
  const updateQuantity = (key, quantity) => setCart((items) => items.map((item) => item.key === key ? { ...item, quantity } : item));
  return <Shell count={count}><main className="store-content">
    <p className="store-kicker">YOUR STORY, GATHERED</p><h1>Your basket</h1>
    {error && <div className="store-alert">{error}</div>}
    {!cart.length ? <div className="store-empty"><h2>There’s nothing here just yet.</h2><p>Find the keepsake that feels like your story.</p><a className="store-button" href="/shop">Explore keepsakes <span>→</span></a></div> :
      <div className="cart-layout"><div className="cart-lines">{cart.map((item) => {
        const selectedRules = (item.product.priceRules || []).filter((rule) => item.priceRuleIds.includes(rule.id));
        const unit = Number(item.product.basePrice) + selectedRules.reduce((sum, rule) => sum + Number(rule.priceAdjustment), 0);
        return <article className="cart-line" key={item.key}><img src={productImages[Math.max(0, item.product.type) % productImages.length]} alt="" /><div className="cart-line-main"><a href={`/product/${encodeURIComponent(item.product.id)}`}><h2>{item.product.name}</h2></a><p>{selectedRules.length ? selectedRules.map((rule) => rule.name).join(" · ") : "Standard edition"}</p><button className="store-text-button" onClick={() => setCart((items) => items.filter((line) => line.key !== item.key))}>Remove</button></div><label className="cart-quantity">Qty<input type="number" min="1" max="100" value={item.quantity} onChange={(event) => updateQuantity(item.key, Math.max(1, Math.min(100, Number(event.target.value) || 1)))} /></label><strong className="cart-line-price">{money(unit * item.quantity)}</strong></article>;
      })}</div><aside className="cart-summary"><p className="store-kicker">ORDER SUMMARY</p><div><span>Subtotal</span><strong>{money(subtotal)}</strong></div><div><span>Deposit to begin (50%)</span><strong>{money(Math.round(subtotal * 50) / 100)}</strong></div><p>Delivery, if applicable, will be confirmed before production.</p><a className="store-button" href="/checkout">Continue to checkout <span>→</span></a></aside></div>}
  </main></Shell>;
}

function CheckoutPage({ cart, setCart, count }) {
  const [form, setForm] = useState({
    customerName: "", customerEmail: "", customerPhone: "", eventName: "", eventDate: "",
    deliveryAddress: "", deliveryCity: "", deliveryState: "", deliveryPostalCode: "", deliveryCountry: "Nigeria",
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const total = cart.reduce((sum, item) => {
    const rules = item.product.priceRules || [];
    const unit = Number(item.product.basePrice) + rules.filter((rule) => item.priceRuleIds.includes(rule.id)).reduce((value, rule) => value + Number(rule.priceAdjustment), 0);
    return sum + unit * item.quantity;
  }, 0);

  const submit = async (event) => {
    event.preventDefault();
    if (!cart.length) return;
    setBusy(true);
    setError("");
    let orderCreated = null;
    try {
      const order = orderCreated = await api("/api/v1/orders/checkout", {
        method: "POST",
        body: JSON.stringify({
          guestOrder: true,
          customerName: form.customerName,
          customerEmail: form.customerEmail,
          customerPhone: form.customerPhone || null,
          eventName: form.eventName || null,
          eventDate: form.eventDate ? new Date(`${form.eventDate}T12:00:00`).toISOString() : null,
          deliveryAddress: form.deliveryAddress,
          deliveryCity: form.deliveryCity,
          deliveryState: form.deliveryState,
          deliveryPostalCode: form.deliveryPostalCode || null,
          deliveryCountry: form.deliveryCountry,
          eventId: null,
          items: cart.map((item) => ({ productId: item.product.id, quantity: item.quantity, priceRuleIds: item.priceRuleIds })),
        }),
      });
      sessionStorage.setItem(`keepsake-track-${order.orderId}`, order.trackingToken);
      sessionStorage.setItem("keepsake-current-tracking-token", order.trackingToken);
      setCart([]);
      const payment = await api(`/api/v1/payments/orders/${order.orderId}/initialize`, {
        method: "POST",
        body: JSON.stringify({ purpose: 0, trackingToken: order.trackingToken }),
      });
      window.location.assign(payment.authorizationUrl);
    } catch (requestError) {
      if (orderCreated?.trackingToken) {
        window.location.assign(`/track?token=${encodeURIComponent(orderCreated.trackingToken)}`);
        return;
      }
      setError(requestError.message);
    } finally {
      setBusy(false);
    }
  };

  return <Shell count={count}><main className="store-content">
    <div className="store-breadcrumb"><a href="/cart">Basket</a><span>/</span><span>Checkout</span></div>
    <p className="store-kicker">ONE LAST LITTLE DETAIL</p><h1>Let’s make it yours.</h1>
    {!cart.length ? <div className="store-empty"><h2>Your basket is empty.</h2><a className="store-button" href="/shop">Browse keepsakes</a></div> :
      <div className="checkout-layout"><form className="checkout-form" onSubmit={submit}>
        <h2>Where should we reach you?</h2><p>Your secure order-tracking link will be sent to this email address.</p>
        {error && <div className="store-alert" role="alert">{error}{error.includes("Paystack") && <p>Your order may already be placed. Use the tracking link from your email to retry payment.</p>}</div>}
        <label>Full name<input required autoComplete="name" maxLength="200" value={form.customerName} onChange={(event) => setForm({ ...form, customerName: event.target.value })} /></label>
        <label>Email address<input required type="email" autoComplete="email" value={form.customerEmail} onChange={(event) => setForm({ ...form, customerEmail: event.target.value })} /></label>
        <label>Phone number <span>Optional</span><input type="tel" autoComplete="tel" maxLength="40" value={form.customerPhone} onChange={(event) => setForm({ ...form, customerPhone: event.target.value })} /></label>
        <h2 className="checkout-section-title">Event details <span>Optional</span></h2>
        <label>Event name<input maxLength="200" value={form.eventName} onChange={(event) => setForm({ ...form, eventName: event.target.value })} placeholder="e.g. Maya & David’s wedding" /></label>
        <label>Event date<input type="date" value={form.eventDate} onChange={(event) => setForm({ ...form, eventDate: event.target.value })} /></label>
        <h2 className="checkout-section-title">Delivery address</h2>
        <label>Street address<input required autoComplete="street-address" maxLength="300" value={form.deliveryAddress} onChange={(event) => setForm({ ...form, deliveryAddress: event.target.value })} /></label>
        <div className="checkout-address-grid">
          <label>City / town<input required autoComplete="address-level2" maxLength="120" value={form.deliveryCity} onChange={(event) => setForm({ ...form, deliveryCity: event.target.value })} /></label>
          <label>State / region<input required autoComplete="address-level1" maxLength="120" value={form.deliveryState} onChange={(event) => setForm({ ...form, deliveryState: event.target.value })} /></label>
          <label>Postal code <span>Optional</span><input autoComplete="postal-code" maxLength="30" value={form.deliveryPostalCode} onChange={(event) => setForm({ ...form, deliveryPostalCode: event.target.value })} /></label>
          <label>Country<input required autoComplete="country-name" maxLength="120" value={form.deliveryCountry} onChange={(event) => setForm({ ...form, deliveryCountry: event.target.value })} /></label>
        </div>
        <div className="checkout-consent"><span>✓</span><p>Pay a 50% deposit today. We’ll confirm the remaining balance and any delivery costs with you before production.</p></div>
        <button className="store-button" disabled={busy}>{busy ? "Creating your secure order…" : `Pay deposit · ${money(Math.round(total * 50) / 100)}`} <span>→</span></button>
      </form><aside className="cart-summary checkout-summary"><p className="store-kicker">YOUR ORDER</p>{cart.map((item) => <div key={item.key}><span>{item.product.name} × {item.quantity}</span><strong>{money((Number(item.product.basePrice) + (item.product.priceRules || []).filter((rule) => item.priceRuleIds.includes(rule.id)).reduce((sum, rule) => sum + Number(rule.priceAdjustment), 0)) * item.quantity)}</strong></div>)}<div className="summary-total"><span>Order total</span><strong>{money(total)}</strong></div><div><span>Due today (50%)</span><strong>{money(Math.round(total * 50) / 100)}</strong></div><p>Final prices are calculated again by KeepSake before your order is saved.</p></aside></div>}
  </main></Shell>;
}

function TrackingPage({ count }) {
  const initialToken = new URLSearchParams(window.location.search).get("token") || "";
  const [token, setToken] = useState(initialToken);
  const [order, setOrder] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [paying, setPaying] = useState(false);

  const loadOrder = async (event) => {
    event?.preventDefault();
    setBusy(true);
    setError("");
    try { setOrder(await api(`/api/v1/orders/track/${encodeURIComponent(token.trim())}`)); }
    catch (requestError) { setOrder(null); setError(requestError.message); }
    finally { setBusy(false); }
  };
  useEffect(() => { if (initialToken) loadOrder(); }, []);

  const payments = order?.payments || [];
  const depositPaid = payments.some((payment) => payment.purpose === "Deposit" && payment.status === "Successful");
  const balancePaid = payments.some((payment) => payment.purpose === "Balance" && payment.status === "Successful");
  const startPayment = async (purpose) => {
    setPaying(true);
    setError("");
    try {
      const result = await api(`/api/v1/payments/orders/${order.id}/initialize`, {
        method: "POST",
        body: JSON.stringify({ purpose: purpose === "Deposit" ? 0 : 1, trackingToken: token }),
      });
      window.location.assign(result.authorizationUrl);
    } catch (requestError) { setError(requestError.message); setPaying(false); }
  };

  return <Shell count={count}><main className="store-content tracking-page">
    <p className="store-kicker">THE STORY SO FAR</p><h1>Track your order.</h1>
    {!order ? <form className="tracking-form" onSubmit={loadOrder}><p>Enter the secure tracking link token from your order email.</p><label>Tracking token<input required autoComplete="off" value={token} onChange={(event) => setToken(event.target.value)} /></label>{error && <div className="store-alert" role="alert">{error}</div>}<button className="store-button" disabled={busy}>{busy ? "Looking up your order…" : "Find my order"} <span>→</span></button></form> :
      <section className="tracking-card"><div className="tracking-card-head"><div><p className="store-kicker">ORDER {order.orderNumber}</p><h2>{order.status}</h2></div><span>Placed {new Date(order.createdAt).toLocaleDateString()}</span></div>
        {(order.eventName || order.deliveryAddress) && <div className="tracking-delivery"><div><strong>Event</strong><span>{order.eventName || "—"}{order.eventDate ? ` · ${new Date(order.eventDate).toLocaleDateString()}` : ""}</span></div><div><strong>Delivery</strong><span>{[order.deliveryAddress, order.deliveryCity, order.deliveryState, order.deliveryPostalCode, order.deliveryCountry].filter(Boolean).join(", ")}</span></div></div>}
        <div className="tracking-timeline">{["Order received", "Deposit paid", "In production", "Ready for print", "Completed"].map((stage, index) => <div className={index <= (order.status === "Completed" ? 4 : order.status === "InProduction" ? 2 : depositPaid ? 1 : 0) ? "complete" : ""} key={stage}><i /><span>{stage}</span></div>)}</div>
        <h3>Your keepsakes</h3><div className="tracking-items">{order.items.map((item, index) => <div key={`${item.productName}-${index}`}><span>{item.productName} × {item.quantity}</span><strong>{money(item.lineTotal)}</strong>{item.options?.length > 0 && <small>{item.options.map((option) => option.name).join(" · ")}</small>}</div>)}</div>
        <div className="tracking-amount"><span>Order total</span><strong>{money(order.totalAmount)}</strong></div>
        <h3>Payment history</h3>{payments.length ? <div className="tracking-items">{payments.map((payment) => <div key={payment.reference}><span>{payment.purpose} · {payment.status}</span><strong>{money(payment.amount, payment.currency)}</strong>{payment.status === "Successful" && <a href={`/receipt/${encodeURIComponent(payment.reference)}?token=${encodeURIComponent(token)}`}>Receipt ↗</a>}</div>)}</div> : <p className="store-muted">No payments have been confirmed yet.</p>}
        {error && <div className="store-alert">{error}</div>}
        {!depositPaid ? <button className="store-button" disabled={paying} onClick={() => startPayment("Deposit")}>{paying ? "Opening secure payment…" : `Pay 50% deposit · ${money(order.depositAmount)}`} <span>→</span></button> :
          !balancePaid && Number(order.balanceAmount) > 0 ? <button className="store-button" disabled={paying} onClick={() => startPayment("Balance")}>{paying ? "Opening secure payment…" : `Pay remaining balance · ${money(order.balanceAmount)}`} <span>→</span></button> :
            <p className="paid-message">✓ Your payments are complete. We’ll keep you updated by email.</p>}
      </section>}
  </main></Shell>;
}

function PaymentResultPage({ count }) {
  const reference = new URLSearchParams(window.location.search).get("reference");
  const trackingToken = sessionStorage.getItem("keepsake-current-tracking-token") || "";
  const [receipt, setReceipt] = useState(null);
  const [error, setError] = useState("");
  const [checking, setChecking] = useState(true);
  useEffect(() => {
    if (!reference) {
      setError("The payment reference is missing.");
      setChecking(false);
      return;
    }
    api(`/api/v1/payments/verify?reference=${encodeURIComponent(reference)}`)
      .then(setReceipt)
      .catch((requestError) => setError(requestError.message))
      .finally(() => setChecking(false));
  }, [reference]);
  return <Shell count={count}><main className="store-content payment-result">
    <p className="store-kicker">SECURE PAYMENT</p>
    {checking ? <><h1>Confirming your payment…</h1><p>We’re checking directly with Paystack. Please don’t close this page yet.</p></> :
      receipt ? <section className="receipt-card"><div className="receipt-check">✓</div><p className="store-kicker">PAYMENT CONFIRMED</p><h1>Thank you, {receipt.customerName}.</h1><p>Your {receipt.purpose.toLowerCase()} payment for order <strong>{receipt.orderNumber}</strong> has been verified.</p><div className="receipt-details"><div><span>Receipt reference</span><strong>{receipt.reference}</strong></div><div><span>Amount paid</span><strong>{money(receipt.amount, receipt.currency)}</strong></div><div><span>Payment date</span><strong>{new Date(receipt.paidAt).toLocaleString()}</strong></div></div><div className="receipt-actions"><button className="store-button" onClick={() => window.print()}>Print receipt <span>↗</span></button><a href={trackingToken ? `/track?token=${encodeURIComponent(trackingToken)}` : "/track"}>Track your order</a></div></section> :
        <section className="store-message"><h1>We couldn’t confirm that payment yet.</h1><p>{error} If your account was charged, wait a moment and retry from your order tracking link. The app only marks a payment successful after Paystack verifies it.</p><a className="store-button" href="/track">Go to order tracking <span>→</span></a></section>}
  </main></Shell>;
}

function PaymentReceiptPage({ count }) {
  const reference = decodeURIComponent(window.location.pathname.slice("/receipt/".length));
  const trackingToken = new URLSearchParams(window.location.search).get("token") || "";
  const [receipt, setReceipt] = useState(null);
  const [error, setError] = useState("");
  useEffect(() => {
    api(`/api/v1/payments/receipt/${encodeURIComponent(reference)}?trackingToken=${encodeURIComponent(trackingToken)}`)
      .then(setReceipt)
      .catch((requestError) => setError(requestError.message));
  }, [reference, trackingToken]);
  return <Shell count={count}><main className="store-content payment-result">
    {receipt ? <section className="receipt-card"><div className="receipt-check">✓</div><p className="store-kicker">KEEP-SAKE PAYMENT RECEIPT</p><h1>Thank you, {receipt.customerName}.</h1><div className="receipt-details"><div><span>Order</span><strong>{receipt.orderNumber}</strong></div><div><span>Payment reference</span><strong>{receipt.reference}</strong></div><div><span>Payment type</span><strong>{receipt.purpose}</strong></div><div><span>Amount paid</span><strong>{money(receipt.amount, receipt.currency)}</strong></div><div><span>Paid at</span><strong>{new Date(receipt.paidAt).toLocaleString()}</strong></div></div><div className="receipt-actions"><button className="store-button" onClick={() => window.print()}>Print receipt <span>↗</span></button><a href={`/track?token=${encodeURIComponent(trackingToken)}`}>Track your order</a></div></section> :
      <section className="store-message"><p className="store-kicker">KEEP-SAKE PAYMENT RECEIPT</p><h1>{error ? "We couldn’t open this receipt." : "Loading your receipt…"}</h1>{error && <p>{error}</p>}</section>}
  </main></Shell>;
}

export default Storefront;
