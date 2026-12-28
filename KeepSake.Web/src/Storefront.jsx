import { useEffect, useState } from "react";
import { apiRequest as api, fileUrl, getSession, homeFor } from "./session.js";
import PaymentReceipt from "./PaymentReceipt.jsx";
import "./storefront.css";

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
const priceOptions = (product) => Array.isArray(product.priceOptions) ? product.priceOptions : [];
const priceOption = (product, key) => priceOptions(product).find((option) => option.key === key) || null;
const selectedPriceOption = (product, item) => priceOption(product, item.priceOptionKey);
const unitPrice = (product, item) => selectedPriceOption(product, item)?.currentPrice ?? null;
const productPriceLabel = (product) => {
  if (product.pricePending) return "Price to be confirmed";
  const prices = priceOptions(product).map((option) => Number(option.currentPrice));
  if (!prices.length) return "Price to be confirmed";
  const [lowest, highest] = [Math.min(...prices), Math.max(...prices)];
  return lowest === highest ? money(lowest) : `${money(lowest)} to ${money(highest)}`;
};
const productImage = (product) => product.imageUrl ? fileUrl(product.imageUrl) : productImages[Math.max(0, product.type) % productImages.length];
const minimumOf = (product) => product.minimumQuantity || 1;
const maximumOf = (product) => product.maximumQuantity || 100;
const clampQuantity = (product, value) => Math.max(minimumOf(product), Math.min(maximumOf(product), Math.round(Number(value)) || minimumOf(product)));
const choiceLabel = (product) => {
  const options = priceOptions(product);
  return options.length > 0 && options.every((option) => option.pageCount) ? "page count" : "option";
};
/** Names of products whose basket total is above what one order allows. */
const overLimit = (cart) => {
  const totals = new Map();
  cart.forEach((item) => totals.set(item.product.id, (totals.get(item.product.id) || 0) + item.quantity));
  return [...new Map(cart.map((item) => [item.product.id, item.product])).values()].filter((product) => totals.get(product.id) > maximumOf(product));
};
const limitMessage = (product) => `${product.name} is limited to ${maximumOf(product)} per order. Larger quantities need a confirmed quote.`;

function readCart() {
  try {
    const value = JSON.parse(localStorage.getItem(CART_KEY) || "[]");
    return Array.isArray(value) ? value : [];
  } catch {
    return [];
  }
}

function Header({ count }) {
  const session = getSession();
  return <header className="store-header"><a href="/" className="store-brand" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a><nav><a href="/shop">Keepsakes</a><a href="/track">Track an order</a><a href={session ? homeFor(session) : "/login"}>{session ? "My account" : "Sign in"}</a></nav><a className="store-cart-link" href="/cart">Basket <span>{count}</span></a></header>;
}

export function Shell({ children, count = readCart().reduce((total, item) => total + item.quantity, 0) }) {
  return <div className="store-shell"><Header count={count} />{children}<footer className="store-footer"><a href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-monogram-primary.svg" alt="DearMemory" /></a><span>For all the days you want to keep.</span><a href="/shop">Explore keepsakes ↗</a></footer></div>;
}

function Storefront() {
  const [products, setProducts] = useState([]);
  const [cart, setCart] = useState(readCart);
  const [error, setError] = useState("");
  const [cartNotice, setCartNotice] = useState("");

  useEffect(() => {
    api("/api/v1/products")
      .then((items) => {
        const catalog = Array.isArray(items) ? items : [];
        setProducts(catalog);
        setCart((current) => current.map((line) => {
          const currentProduct = catalog.find((product) => product.id === line.product.id);
          return currentProduct ? { ...line, product: currentProduct } : line;
        }));
      })
      .catch((requestError) => setError(requestError.message));
  }, []);

  useEffect(() => {
    localStorage.setItem(CART_KEY, JSON.stringify(cart));
  }, [cart]);

  const count = cart.reduce((total, item) => total + item.quantity, 0);
  const path = window.location.pathname;
  const productId = path.startsWith("/product/") ? decodeURIComponent(path.slice("/product/".length)) : null;

  const addToCart = (product, quantity, selectedOption) => {
    if (product.pricePending || !selectedOption) {
      setCartNotice(product.pricePending ? "Price to be confirmed. This product is not available for paid checkout yet." : `Choose a ${choiceLabel(product)} before adding this keepsake.`);
      return;
    }
    const key = `${product.id}:${selectedOption.key}`;
    const existing = cart.find((item) => item.key === key);
    const inBasket = cart.filter((item) => item.product.id === product.id).reduce((total, item) => total + item.quantity, 0);
    if (inBasket + quantity > maximumOf(product)) {
      setCartNotice(limitMessage(product));
      return;
    }
    const nextCart = existing
      ? cart.map((item) => item.key === key ? { ...item, quantity: item.quantity + quantity } : item)
      : [...cart, {
        key,
        product,
        quantity,
        priceOptionKey: selectedOption.key,
        pageCount: selectedOption.pageCount,
      }];
    localStorage.setItem(CART_KEY, JSON.stringify(nextCart));
    setCart(nextCart);
    setCartNotice("");
    window.location.href = "/cart";
  };

  if (path.startsWith("/receipt/")) return <PaymentReceiptPage count={count} />;
  if (path === "/cart") return <CartPage cart={cart} setCart={setCart} count={count} error={error} notice={cartNotice} />;
  if (path === "/checkout") return <CheckoutPage cart={cart} setCart={setCart} count={count} />;
  if (path === "/track") return <TrackingPage count={count} />;
  if (path === "/payment/verify") return <PaymentResultPage count={count} />;
  if (productId) {
    const product = products.find((item) => item.id === productId);
    return product
      ? <ProductPage product={product} count={count} onAdd={addToCart} notice={cartNotice} />
      : <Shell count={count}><section className="store-message"><p className="store-kicker">A LITTLE PATIENCE</p><h1>{error ? "We couldn’t load this keepsake." : "Finding your keepsake…"}</h1>{error && <p>{error}</p>}<a className="store-button" href="/shop">Browse all keepsakes</a></section></Shell>;
  }
  return <CatalogPage products={products} count={count} error={error} />;
}

function CatalogPage({ products, count, error }) {
  return <Shell count={count}>
    <section className="store-hero"><div><p className="store-kicker">MADE FOR YOUR MILESTONES</p><h1>Choose a way to <em>remember.</em></h1><p>Thoughtful keepsakes for the moments, the people and all the little details you want to hold onto.</p></div><img src={productImages[0]} alt="A couple sharing a joyful celebration" /></section>
    <section className="catalog-section"><div className="catalog-heading"><div><p className="store-kicker">THE KEEPSAKE COLLECTION</p><h2>Made to be kept.</h2></div><span>{products.length} keepsakes</span></div>
      <p className="vat-note">All listed prices include VAT. Delivery is a separate cost.</p>
      {error && <div className="store-alert" role="alert">{error}</div>}
      {!products.length && !error && <div className="store-loading">Preparing the collection…</div>}
      <div className="catalog-grid">{products.map((product, index) => <a className="catalog-card" href={`/product/${encodeURIComponent(product.id)}`} key={product.id}>
        <div className="catalog-image"><img src={productImage(product)} alt={product.name} loading="lazy" /><span>{String(index + 1).padStart(2, "0")} / {(product.kindName || "Keepsake").toUpperCase()}</span></div>
        <div className="catalog-card-copy"><div><h3>{product.name}</h3><p>{product.description || "A considered keepsake, made just for your story."}</p></div><strong>{productPriceLabel(product)}{!product.pricePending && minimumOf(product) > 1 ? " per copy" : ""} <span>↗</span></strong></div>
      </a>)}</div>
    </section>
  </Shell>;
}

function ProductPage({ product, count, onAdd, notice }) {
  const [quantity, setQuantity] = useState(minimumOf(product));
  const options = priceOptions(product);
  const [selectedKey, setSelectedKey] = useState(options.length === 1 ? options[0].key : "");
  const option = priceOption(product, selectedKey);
  const price = option?.currentPrice ?? null;
  const choice = choiceLabel(product);
  const [minimum, maximum] = [minimumOf(product), maximumOf(product)];
  return <Shell count={count}>
    <div className="store-breadcrumb"><a href="/shop">Keepsakes</a><span>/</span><span>{product.name}</span></div>
    <main className="product-detail">
      <div className="product-detail-image"><img src={productImage(product)} alt={product.name} /></div>
      <div className="product-detail-copy"><p className="store-kicker">{(product.kindName || "A keepsake for your story").toUpperCase()}</p><h1>{product.name}</h1><p className="product-description">{product.description || "A beautifully made keepsake for the moments and people you want to remember."}</p>
        <div className="product-price">{price == null ? productPriceLabel(product) : money(price)}{!product.pricePending && <small> {option ? (minimum > 1 ? "per copy" : "per keepsake") : `${minimum > 1 ? "per copy. " : ""}Choose a ${choice}`}</small>}</div>
        {options.length > 0 && <label className="page-count-select">{choice === "option" ? "Option" : "Page count"}<select value={selectedKey} onChange={(event) => setSelectedKey(event.target.value)}><option value="">{choice === "option" ? "Choose an option" : "Choose pages"}</option>{options.map((item) => <option key={item.key} value={item.key}>{item.name}{item.launchPriceActive ? ` · launch ${money(item.currentPrice)}` : ` · ${money(item.currentPrice)}`}</option>)}</select></label>}
        {product.specification && <p className="product-reassurance">{product.specification}</p>}
        {product.pricePending && <p className="product-reassurance">We’ll open checkout for this keepsake when its price is confirmed.</p>}
        <label className="quantity-control">Quantity <input type="number" min={minimum} max={maximum} value={quantity} disabled={minimum === maximum} onChange={(event) => setQuantity(event.target.value)} onBlur={() => setQuantity(clampQuantity(product, quantity))} /></label>
        {minimum > 1 && <p className="product-reassurance">Minimum order: {minimum} copies. More than {maximum} copies need a confirmed quote.</p>}
        {!product.pricePending && <div className="product-detail-total"><span>Estimated total</span><strong>{price == null ? `Choose a ${choice}` : money(price * clampQuantity(product, quantity))}</strong></div>}
        <p className="vat-note">All listed prices include VAT. Delivery is a separate cost.</p>
        <button className="store-button" type="button" disabled={product.pricePending || !option} onClick={() => onAdd(product, clampQuantity(product, quantity), option)}>{product.pricePending ? "Price to be confirmed" : "Add to basket"} <span>→</span></button>
        {notice && <p className="store-alert" role="status">{notice}</p>}
        {!product.pricePending && <p className="product-reassurance">Your price is confirmed securely at checkout. Pay a 50% deposit to begin.</p>}
      </div>
    </main>
  </Shell>;
}

function CartPage({ cart, setCart, count, error, notice }) {
  const subtotal = cart.reduce((sum, item) => {
    return sum + (unitPrice(item.product, item) || 0) * item.quantity;
  }, 0);
  const hasUnpricedItems = cart.some((item) => item.product.pricePending || unitPrice(item.product, item) == null);
  const overLimitProducts = overLimit(cart);
  const eventId = cart[0]?.eventId || null;
  const mixedEvents = cart.some((item) => (item.eventId || null) !== eventId);
  const discountPercent = eventId && !mixedEvents ? Number(cart[0]?.guestDiscountPercent || 0) : 0;
  const discount = Math.round(subtotal * discountPercent) / 100;
  const total = subtotal - discount;
  const updateQuantity = (key, quantity) => setCart((items) => items.map((item) => item.key === key ? { ...item, quantity } : item));
  return <Shell count={count}><main className="store-content">
    <p className="store-kicker">YOUR STORY, GATHERED</p><h1>Your basket</h1>
    {error && <div className="store-alert">{error}</div>}
    {notice && <div className="store-alert" role="status">{notice}</div>}
    {!cart.length ? <div className="store-empty"><h2>There’s nothing here just yet.</h2><p>Find the keepsake that feels like your story.</p><a className="store-button" href="/shop">Explore keepsakes <span>→</span></a></div> :
      <div className="cart-layout"><div className="cart-lines">{mixedEvents && <div className="store-alert">This basket contains items from different guest events. Remove items from one event before checkout.</div>}{hasUnpricedItems && <div className="store-alert">An item in your basket has no confirmed price. Remove it before starting paid checkout.</div>}{overLimitProducts.map((product) => <div className="store-alert" key={product.id}>{limitMessage(product)}</div>)}{cart.map((item) => {
        const option = selectedPriceOption(item.product, item);
        const unit = unitPrice(item.product, item);
        return <article className="cart-line" key={item.key}><img src={productImage(item.product)} alt="" /><div className="cart-line-main"><a href={`/product/${encodeURIComponent(item.product.id)}`}><h2>{item.product.name}</h2></a><p>{option?.name || (item.product.pricePending ? "Price to be confirmed" : "Choose a page count")}</p><button className="store-text-button" onClick={() => setCart((items) => items.filter((line) => line.key !== item.key))}>Remove</button></div><label className="cart-quantity">Qty<input type="number" min={minimumOf(item.product)} max={maximumOf(item.product)} disabled={minimumOf(item.product) === maximumOf(item.product)} value={item.quantity} onChange={(event) => updateQuantity(item.key, clampQuantity(item.product, event.target.value))} /></label><strong className="cart-line-price">{unit == null ? "Price pending" : money(unit * item.quantity)}</strong></article>;
      })}</div><aside className="cart-summary"><p className="store-kicker">ORDER SUMMARY</p><div><span>Subtotal</span><strong>{money(subtotal)}</strong></div>{discount > 0 && <div><span>Event guest discount ({discountPercent}%)</span><strong>−{money(discount)}</strong></div>}<div><span>Order total</span><strong>{money(total)}</strong></div><div><span>Deposit to begin (50%)</span><strong>{money(Math.round(total * 50) / 100)}</strong></div><p className="vat-note">All listed prices include VAT. Delivery is a separate cost.</p><p>Delivery, if applicable, will be confirmed before production.</p>{mixedEvents ? <button className="store-button" onClick={() => setCart([])}>Clear basket to start over</button> : hasUnpricedItems || overLimitProducts.length > 0 ? <button className="store-button" disabled>Review basket items before checkout</button> : <a className="store-button" href="/checkout">Continue to checkout <span>→</span></a>}</aside></div>}
  </main></Shell>;
}

function CheckoutPage({ cart, setCart, count }) {
  const session = getSession();
  const [form, setForm] = useState({
    customerName: session?.fullName || "", customerEmail: session?.email || "", customerPhone: "", eventName: "", eventDate: "",
    deliveryAddress: "", deliveryCity: "", deliveryState: "", deliveryPostalCode: "", deliveryCountry: "Nigeria",
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const subtotal = cart.reduce((sum, item) => {
    return sum + (unitPrice(item.product, item) || 0) * item.quantity;
  }, 0);
  const hasUnpricedItems = cart.some((item) => item.product.pricePending || unitPrice(item.product, item) == null);
  const overLimitProducts = overLimit(cart);
  const eventId = cart[0]?.eventId || null;
  const mixedEvents = cart.some((item) => (item.eventId || null) !== eventId);
  const discountPercent = eventId && !mixedEvents ? Number(cart[0]?.guestDiscountPercent || 0) : 0;
  const discount = Math.round(subtotal * discountPercent) / 100;
  const total = subtotal - discount;

  const submit = async (event) => {
    event.preventDefault();
    if (!cart.length || hasUnpricedItems || overLimitProducts.length > 0) return;
    if (mixedEvents) {
      setError("Your basket contains items from different event offers. Return to your basket and clear it before checkout.");
      return;
    }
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
          eventName: form.eventName || cart[0]?.eventName || null,
          eventDate: form.eventDate ? new Date(`${form.eventDate}T12:00:00`).toISOString() : null,
          deliveryAddress: form.deliveryAddress,
          deliveryCity: form.deliveryCity,
          deliveryState: form.deliveryState,
          deliveryPostalCode: form.deliveryPostalCode || null,
          deliveryCountry: form.deliveryCountry,
          eventId,
          items: cart.map((item) => ({ productId: item.product.id, quantity: item.quantity, pageCount: item.pageCount, priceOptionKey: item.priceOptionKey })),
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
        <h2>Where should we reach you?</h2><p>Your secure order-tracking link will be sent to this email address. {session ? "This order will also appear in your account." : <><a href="/login?next=/checkout">Sign in</a> to keep this order in your account.</>}</p>
        {error && <div className="store-alert" role="alert">{error}{error.includes("Paystack") && <p>Your order may already be placed. Use the tracking link from your email to retry payment.</p>}</div>}
        {hasUnpricedItems && <div className="store-alert" role="alert">Remove any item with an unconfirmed price before checkout. No payment will be started for an unpriced product.</div>}
        {overLimitProducts.map((product) => <div className="store-alert" role="alert" key={product.id}>{limitMessage(product)}</div>)}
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
        {discountPercent > 0 && <div className="checkout-consent"><span>✓</span><p>Your {discountPercent}% event guest discount is applied to this order.</p></div>}
        <div className="checkout-consent"><span>✓</span><p>Pay a 50% deposit today. We’ll confirm the remaining balance and any delivery costs with you before production.</p></div>
        <p className="vat-note">All catalogue prices include VAT. Delivery is a separate cost.</p>
        <button className="store-button" disabled={busy || hasUnpricedItems || overLimitProducts.length > 0}>{busy ? "Creating your secure order…" : `Pay deposit · ${money(Math.round(total * 50) / 100)}`} <span>→</span></button>
      </form><aside className="cart-summary checkout-summary"><p className="store-kicker">YOUR ORDER</p>{cart.map((item) => <div key={item.key}><span>{item.product.name} · {selectedPriceOption(item.product, item)?.name || "Unconfirmed price"} × {item.quantity}</span><strong>{unitPrice(item.product, item) == null ? "Price pending" : money(unitPrice(item.product, item) * item.quantity)}</strong></div>)}<div><span>Subtotal</span><strong>{money(subtotal)}</strong></div>{discount > 0 && <div><span>Event guest discount ({discountPercent}%)</span><strong>−{money(discount)}</strong></div>}<div className="summary-total"><span>Order total</span><strong>{money(total)}</strong></div><div><span>Due today (50%)</span><strong>{money(Math.round(total * 50) / 100)}</strong></div><p>Final prices and guest discounts are recalculated by the server before your order is saved.</p><p className="vat-note">All prices include VAT. Delivery is separate.</p></aside></div>}
  </main></Shell>;
}

function TrackingPage({ count }) {
  const initialToken = new URLSearchParams(window.location.search).get("token") || "";
  const [token, setToken] = useState(initialToken);
  const [order, setOrder] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [paying, setPaying] = useState(false);
  const [bookBusy, setBookBusy] = useState(false);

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
  const includesTravelBook = order?.hasTravelBook;
  const travelBookPageCount = order?.items?.find((item) => /travel book/i.test(item.productName))
    ?.options?.find((option) => Number.isInteger(option.pageCount))?.pageCount || 24;
  const openTravelBook = async () => {
    setBookBusy(true);
    setError("");
    try {
      const result = await api(`/api/v1/travel-books/orders/${encodeURIComponent(order.id)}`, {
        method: "POST",
        body: JSON.stringify({
          title: order.eventName ? `${order.eventName} Travel Book` : "My Travel Book",
          templateName: "classic",
          pageCount: travelBookPageCount,
          trackingToken: token,
        }),
      });
      window.location.assign(`/travel-books/${encodeURIComponent(result.id)}?token=${encodeURIComponent(token)}`);
    } catch (requestError) { setError(requestError.message); }
    finally { setBookBusy(false); }
  };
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
    {!order ? <form className="tracking-form" onSubmit={loadOrder}><p>Enter the secure tracking link token from your order email, or <a href="/login?next=/account">sign in</a> to see every order in your account.</p><label>Tracking token<input required autoComplete="off" value={token} onChange={(event) => setToken(event.target.value)} /></label>{error && <div className="store-alert" role="alert">{error}</div>}<button className="store-button" disabled={busy}>{busy ? "Looking up your order…" : "Find my order"} <span>→</span></button></form> :
      <section className="tracking-card"><div className="tracking-card-head"><div><p className="store-kicker">ORDER {order.orderNumber}</p><h2>{order.status}</h2></div><span>Placed {new Date(order.createdAt).toLocaleDateString()}</span></div>
        {(order.eventName || order.deliveryAddress) && <div className="tracking-delivery"><div><strong>Event</strong><span>{order.eventName || "—"}{order.eventDate ? ` · ${new Date(order.eventDate).toLocaleDateString()}` : ""}</span></div><div><strong>Delivery</strong><span>{[order.deliveryAddress, order.deliveryCity, order.deliveryState, order.deliveryPostalCode, order.deliveryCountry].filter(Boolean).join(", ")}</span></div></div>}
        <div className="tracking-timeline">{["Order received", "Deposit paid", "In production", "Ready for print", "Completed"].map((stage, index) => <div className={index <= (order.status === "Completed" ? 4 : order.status === "InProduction" ? 2 : depositPaid ? 1 : 0) ? "complete" : ""} key={stage}><i /><span>{stage}</span></div>)}</div>
        <h3>Your keepsakes</h3><div className="tracking-items">{order.items.map((item, index) => <div key={`${item.productName}-${index}`}><span>{item.productName} × {item.quantity}</span><strong>{money(item.lineTotal)}</strong>{item.options?.length > 0 && <small>{item.options.map((option) => option.name).join(" · ")}</small>}</div>)}</div>
        <div className="tracking-amount">{order.discountAmount > 0 && <><span>Subtotal</span><strong>{money(order.subtotal)}</strong><span>Event discount</span><strong>−{money(order.discountAmount)}</strong></>}<span>Order total</span><strong>{money(order.totalAmount)}</strong></div>
        {includesTravelBook && <div className="travel-book-track-entry"><div><strong>Your Travel Book</strong><span>Design your pages, save a digital PDF, or submit the book for printing.</span></div><button className="store-button" disabled={bookBusy || !depositPaid} onClick={openTravelBook}>{bookBusy ? "Opening editor…" : depositPaid ? "Open Travel Book editor →" : "Pay your deposit to start editing"}</button></div>}
        <p className="store-muted">Proofs are approved in your account. <a href="/login?next=/account">Sign in or create an account</a> with {order.customerEmail}.</p>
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
    {checking ? <><p className="store-kicker">SECURE PAYMENT</p><h1>Confirming your payment…</h1><p>We’re checking directly with Paystack. Please don’t close this page yet.</p></> :
      receipt ? <PaymentReceipt receipt={receipt} orderHref={trackingToken ? `/track?token=${encodeURIComponent(trackingToken)}` : getSession() ? "/account" : "/track"} /> :
        <section className="store-message"><h1>We couldn’t confirm that payment yet.</h1><p>{error} If your account was charged, wait a moment and retry from your order tracking link. The app only marks a payment successful after Paystack verifies it.</p><a className="store-button" href={trackingToken ? `/track?token=${encodeURIComponent(trackingToken)}` : getSession() ? "/account" : "/track"}>Go to your order <span>→</span></a></section>}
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
    {receipt ? <PaymentReceipt receipt={receipt} orderHref={trackingToken ? `/track?token=${encodeURIComponent(trackingToken)}` : "/account"} /> :
      <section className="store-message"><p className="store-kicker">DEARMEMORY PAYMENT RECEIPT</p><h1>{error ? "We couldn’t open this receipt." : "Loading your receipt…"}</h1>{error && <p>{error}</p>}</section>}
  </main></Shell>;
}

export default Storefront;
