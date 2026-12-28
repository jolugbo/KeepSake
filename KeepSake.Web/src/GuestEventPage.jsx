import { useEffect, useMemo, useState } from "react";
import { apiRequest as request, fileUrl } from "./session.js";
import "./guest-event.css";

const CART_KEY = "keepsake-shopping-cart";
const images = [
  "https://images.unsplash.com/photo-1511285560929-80b456fea0bc?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1464366400600-7168b8af9bc3?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1519741497674-611481863552?auto=format&fit=crop&w=900&q=82",
  "https://images.unsplash.com/photo-1532712938310-34cb3982ef74?auto=format&fit=crop&w=900&q=82",
];
const money = (value) => new Intl.NumberFormat("en-NG", { style: "currency", currency: "NGN", maximumFractionDigits: 0 }).format(value || 0);

function readCart() {
  try {
    const stored = JSON.parse(localStorage.getItem(CART_KEY) || "[]");
    return Array.isArray(stored) ? stored : [];
  } catch { return []; }
}

export default function GuestEventPage() {
  const guestCode = decodeURIComponent(window.location.pathname.slice("/event/".length));
  const [event, setEvent] = useState(null);
  const [products, setProducts] = useState([]);
  const [file, setFile] = useState(null);
  const [selections, setSelections] = useState({});
  const [quantities, setQuantities] = useState({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [basketError, setBasketError] = useState("");

  const loadEvent = async () => {
    const result = await request(`/api/v1/events/guest/${encodeURIComponent(guestCode)}`);
    setEvent(result);
  };
  useEffect(() => {
    let active = true;
    Promise.all([
      request(`/api/v1/events/guest/${encodeURIComponent(guestCode)}`),
      request("/api/v1/products"),
    ]).then(([guestEvent, catalog]) => {
      if (active) {
        setEvent(guestEvent);
        setProducts(Array.isArray(catalog) ? catalog : []);
      }
    }).catch((requestError) => { if (active) setError(requestError.message); });
    return () => { active = false; };
  }, [guestCode]);

  const eventDate = useMemo(() => event?.eventDate ? new Date(event.eventDate).toLocaleDateString("en-GB", { dateStyle: "long" }) : "", [event?.eventDate]);
  const addToBasket = (product, option, quantity) => {
    if (product.pricePending || !option) {
      setBasketError(product.pricePending ? "Price to be confirmed. This product is not available for paid checkout yet." : "Choose an option before adding this keepsake.");
      return;
    }
    const cart = readCart();
    if (cart.some((item) => item.eventId !== event.id)) {
      setBasketError("Your basket has items from another event or the regular shop. Clear the basket before adding these guest-offer items.");
      return;
    }
    const maximum = product.maximumQuantity || 100;
    if (cart.filter((item) => item.product.id === product.id).reduce((total, item) => total + item.quantity, 0) + quantity > maximum) {
      setBasketError(`${product.name} is limited to ${maximum} per order. Larger quantities need a confirmed quote.`);
      return;
    }
    setBasketError("");
    const key = `${product.id}:${event.id}:${option.key}`;
    const existing = cart.find((item) => item.key === key);
    const next = existing
      ? cart.map((item) => item.key === key ? { ...item, quantity: item.quantity + quantity } : item)
      : [...cart, {
        key,
        product,
        quantity,
        priceOptionKey: option.key,
        pageCount: option.pageCount,
        eventId: event.id,
        eventCode: event.guestCode,
        eventName: event.name,
        guestDiscountPercent: event.guestDiscountPercent,
      }];
    localStorage.setItem(CART_KEY, JSON.stringify(next));
    window.location.assign("/cart");
  };

  const submitPhoto = async (e) => {
    e.preventDefault();
    if (!file) return;
    const form = e.currentTarget;
    setBusy(true);
    setError("");
    setNotice("");
    try {
      const body = new FormData();
      body.append("uploadFile", file);
      await request(`/api/v1/photos/guest/${encodeURIComponent(guestCode)}`, { method: "POST", body });
      setFile(null);
      form.reset();
      setNotice("Thank you — your photo is submitted and will appear after the event team reviews it.");
      await loadEvent();
    } catch (requestError) { setError(requestError.message); }
    finally { setBusy(false); }
  };

  if (error && !event) return <main className="guest-event-shell"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a><section className="guest-event-message"><p>EVENT PAGE</p><h1>This guest page isn’t available.</h1><span>{error}</span><a href="/">Return to DearMemory</a></section></main>;
  if (!event) return <main className="guest-event-shell"><div className="guest-event-message">Opening your event page…</div></main>;

  const discount = Number(event.guestDiscountPercent || 0);
  return <main className="guest-event-shell">
    <header className="guest-header"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-logo-primary.svg" alt="DearMemory" /></a><a href="/shop">Explore keepsakes ↗</a></header>
    <section className="guest-hero">
      <div className="guest-hero-image"><img src={images[2]} alt="" /><span>THE DAY WE’RE KEEPING</span></div>
      <div className="guest-hero-copy"><p className="guest-kicker">A LITTLE PAGE FOR A BIG DAY</p><h1>{event.name}</h1>{eventDate && <p className="guest-date">{eventDate}</p>}<p>{event.description || "A place for everyone to share the photographs and moments that made this celebration special."}</p>
        {discount > 0 && <div className="guest-discount"><strong>{discount}% off</strong><span>keepsakes made for this celebration</span></div>}
        <a className="guest-button" href="#guest-keepsakes">Browse guest keepsakes ↓</a>
      </div>
    </section>
    <section className="guest-gallery-section">
      <div className="guest-section-heading"><div><p className="guest-kicker">EVERY ANGLE, EVERY LITTLE MOMENT</p><h2>The celebration <em>gallery.</em></h2></div><span>{event.photos.length} shared {event.photos.length === 1 ? "photo" : "photos"}</span></div>
      {event.photos.length ? <div className="guest-photo-grid">{event.photos.map((photo) => <figure key={photo.id}><img src={fileUrl(photo.fileUrl)} alt="A guest memory from this event" loading="lazy" /></figure>)}</div> :
        <div className="guest-gallery-empty"><span>✳</span><p>The gallery is waiting for its first approved photo.</p></div>}
    </section>
    <section className="guest-share">
      <div><p className="guest-kicker">YOU WERE THERE, TOO</p><h2>Add your moment<br />to the <em>story.</em></h2><p>Share one of your favourite photos from the celebration. The event team will review it before it appears in the gallery.</p></div>
      <form className="guest-upload-form" onSubmit={submitPhoto}>
        <label className="guest-dropzone"><span className="guest-upload-icon">＋</span><strong>{file ? file.name : "Choose a photo to share"}</strong><small>JPEG, PNG or WebP · up to 8 MB</small><input type="file" accept="image/jpeg,image/png,image/webp" onChange={(e) => setFile(e.target.files?.[0] || null)} required /></label>
        <label className="guest-photo-consent"><input type="checkbox" required /><span>I have permission to share this photo and understand the event team will review it before publication.</span></label>
        {error && <p className="guest-error" role="alert">{error}</p>}{notice && <p className="guest-notice" role="status">{notice}</p>}
        <button className="guest-button" disabled={busy || !file}>{busy ? "Sending your photo…" : "Submit for review →"}</button>
      </form>
    </section>
    <section className="guest-products" id="guest-keepsakes"><div className="guest-section-heading"><div><p className="guest-kicker">A MEMORY TO TAKE HOME</p><h2>Make it a <em>keepsake.</em></h2></div>{discount > 0 && <span>Your {discount}% guest offer is applied at checkout</span>}</div>
      {basketError && <p className="guest-error" role="alert">{basketError} <a href="/cart">Review your basket</a></p>}
      <div className="guest-product-grid">{products.map((product) => {
        const options = Array.isArray(product.priceOptions) ? product.priceOptions : [];
        const selectedKey = selections[product.id] ?? (options.length === 1 ? options[0].key : "");
        const selectedOption = options.find((option) => option.key === selectedKey) || null;
        const minimum = product.minimumQuantity || 1;
        const maximum = product.maximumQuantity || 100;
        const quantity = quantities[product.id] ?? minimum;
        const clamp = (value) => Math.max(minimum, Math.min(maximum, Math.round(Number(value)) || minimum));
        const byPages = options.length > 0 && options.every((option) => option.pageCount);
        const listedPrices = options.map((option) => Number(option.currentPrice));
        const [lowest, highest] = [Math.min(...listedPrices), Math.max(...listedPrices)];
        const perCopy = minimum > 1 ? " per copy" : "";
        const priceLabel = selectedOption ? `${money(selectedOption.currentPrice)}${perCopy}`
          : listedPrices.length ? `${lowest === highest ? money(lowest) : `${money(lowest)} to ${money(highest)}`}${perCopy}` : "Price to be confirmed";
        const exactPrice = selectedOption ? Number(selectedOption.currentPrice) : null;
        return <article className="guest-product-card" key={product.id}><img src={product.imageUrl ? fileUrl(product.imageUrl) : images[Math.max(0, product.type) % images.length]} alt="" loading="lazy" /><div><p>{product.description || "A thoughtful way to hold on to the day."}</p><h3>{product.name}</h3>
          {options.length > 0 && <label className="guest-page-count">{byPages ? "Page count" : "Option"}<select value={selectedKey} onChange={(e) => setSelections((current) => ({ ...current, [product.id]: e.target.value }))}><option value="">{byPages ? "Choose pages" : "Choose an option"}</option>{options.map((option) => <option key={option.key} value={option.key}>{option.name} · {money(option.currentPrice)}</option>)}</select></label>}
          <div className="guest-product-price">{discount > 0 && exactPrice !== null && <del>{money(exactPrice)}</del>}<strong>{exactPrice !== null && discount > 0 ? `${money(exactPrice * (100 - discount) / 100)}${perCopy}` : priceLabel}</strong></div>
          <p className="guest-pricing-note">{product.specification ? `${product.specification}. ` : ""}{minimum > 1 ? `Minimum ${minimum} copies. ` : ""}All listed prices include VAT; delivery is separate.</p>
          <label className="guest-quantity">Quantity<input type="number" min={minimum} max={maximum} disabled={minimum === maximum} value={quantity} onChange={(e) => setQuantities((current) => ({ ...current, [product.id]: e.target.value }))} onBlur={() => setQuantities((current) => ({ ...current, [product.id]: clamp(quantity) }))} /></label>
          {exactPrice !== null && <p className="guest-pricing-note">Estimated total for {clamp(quantity)}{discount > 0 ? ` with your ${discount}% guest discount` : ""}: <strong>{money(exactPrice * clamp(quantity) * (100 - discount) / 100)}</strong></p>}
          <button className="guest-button" disabled={product.pricePending || !selectedOption} onClick={() => addToBasket(product, selectedOption, clamp(quantity))}>{product.pricePending ? "Price to be confirmed" : "Add to basket →"}</button></div></article>;
      })}</div>
    </section>
    <footer className="guest-footer"><a className="guest-brand" href="/" aria-label="DearMemory home"><img src="/brand/dearmemory-monogram-primary.svg" alt="DearMemory" /></a><span>For all the days you want to keep.</span><a href="/track">Track an order</a></footer>
  </main>;
}
